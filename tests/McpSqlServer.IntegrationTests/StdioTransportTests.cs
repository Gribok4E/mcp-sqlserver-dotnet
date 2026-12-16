using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McpSqlServer.IntegrationTests;

public sealed class StdioTransportTests(SqlServerFixture sql)
{
    [Fact]
    public async Task The_server_runs_as_a_child_process_over_standard_input_and_output()
    {
        var errorLines = new List<string>();
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "McpSqlServer.Server.dll"), "--stdio"],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["ConnectionStrings__SqlServer"] = sql.ReaderConnectionString,
                ["Safety__AllowedSchemas__0"] = "rental",
            },
            StandardErrorLines = line =>
            {
                lock (errorLines)
                {
                    errorLines.Add(line);
                }
            },
        });

        await using var client = await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken);
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var result = await client.CallToolAsync(
            "run_query",
            new Dictionary<string, object?> { ["sql"] = "SELECT COUNT(*) AS Stations FROM rental.Stations" },
            cancellationToken: TestContext.Current.CancellationToken);
        var refused = await client.CallToolAsync(
            "run_query",
            new Dictionary<string, object?> { ["sql"] = "DROP TABLE rental.Stations" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(5, tools.Count);
        Assert.NotEqual(true, result.IsError);
        Assert.Contains("\"rows\":[[12]]", Text(result));
        Assert.True(refused.IsError);
        Assert.StartsWith("not_a_select", Text(refused), StringComparison.Ordinal);

        await client.DisposeAsync();
        lock (errorLines)
        {
            Assert.Contains(errorLines, line => line.Contains("\"Category\":\"McpSqlServer.Audit\"", StringComparison.Ordinal) && line.Contains("\"Outcome\":\"rejected\"", StringComparison.Ordinal));
        }
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
}
