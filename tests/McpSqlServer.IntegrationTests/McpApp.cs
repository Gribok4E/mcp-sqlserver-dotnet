using System.Collections.Concurrent;
using System.Text.Json;
using McpSqlServer.Audit;
using McpSqlServer.Validation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McpSqlServer.IntegrationTests;

/// <summary>The server in memory with its own settings. Each test builds the one it needs, so tests share no state.</summary>
public sealed class McpApp : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["Safety:AllowedSchemas:0"] = "rental",
        ["Safety:AllowedSchemas:1"] = "crm",
        ["Safety:DeniedColumns:0"] = "crm.Customers.Email",
        ["Safety:DeniedColumns:1"] = "crm.Customers.Phone",
    };

    private bool _acceptEverything;

    public McpApp(string connectionString)
    {
        _settings["ConnectionStrings:SqlServer"] = connectionString;
    }

    public CapturingAuditLog Audit { get; } = new();

    public McpApp With(string key, string? value)
    {
        _settings[key] = value;
        return this;
    }

    public McpApp Without(string key)
    {
        _settings.Remove(key);
        return this;
    }

    /// <summary>Switches the statement validator off, to test the layers behind it alone.</summary>
    public McpApp WithoutValidator()
    {
        _acceptEverything = true;
        return this;
    }

    public async Task<McpClient> ConnectAsync()
    {
        var options = new HttpClientTransportOptions
        {
            Endpoint = new Uri(Server.BaseAddress, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
        };

        return await McpClient.CreateAsync(new HttpClientTransport(options, CreateClient(), ownsHttpClient: true), cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>Connects, calls one tool through the MCP protocol and returns what the client received.</summary>
    public async Task<ToolReply> CallAsync(string tool, object? arguments = null)
    {
        await using var client = await ConnectAsync();
        var map = arguments is null
            ? null
            : JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(property => property.Name, property => (object?)property.Value);

        var result = await client.CallToolAsync(tool, map, cancellationToken: TestContext.Current.CancellationToken);
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        var structured = result.StructuredContent is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(result.StructuredContent);
        return new ToolReply(result.IsError == true, text, structured);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAuditLog>();
            services.AddSingleton<IAuditLog>(Audit);

            if (_acceptEverything)
            {
                services.RemoveAll<IStatementValidator>();
                services.AddSingleton<IStatementValidator, AcceptEverythingValidator>();
            }
        });
    }
}

public sealed record ToolReply(bool IsError, string Text, JsonElement? Structured)
{
    public JsonElement Data => Structured ?? throw new InvalidOperationException($"The reply has no structured content: {Text}");

    /// <summary>The reason code at the start of an error text.</summary>
    public string Reason => Text.Split(':')[0];
}

public sealed class CapturingAuditLog : IAuditLog
{
    private readonly ConcurrentQueue<AuditRecord> _records = new();

    public IReadOnlyList<AuditRecord> Records => [.. _records];

    public void Write(AuditRecord record) => _records.Enqueue(record);
}

internal sealed class AcceptEverythingValidator : IStatementValidator
{
    public ValidationResult Validate(string sql) =>
        ValidationResult.Accepted(new ValidatedStatement(sql, StatementNormalizer.Normalize(sql), new HashSet<string>()));
}
