using McpSqlServer;
using McpSqlServer.Health;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

AppDomain.CurrentDomain.UnhandledException += (_, unhandled) =>
{
    Console.Error.WriteLine(unhandled.ExceptionObject is OptionsValidationException invalid
        ? $"Configuration is not valid: {string.Join(" ", invalid.Failures)}"
        : unhandled.ExceptionObject);
    Environment.Exit(1);
};

if (args.Contains("--stdio"))
{
    var stdio = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
    stdio.Logging.ClearProviders();
    stdio.Logging.AddJsonConsole(options => options.UseUtcTimestamp = true);
    stdio.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    stdio.Services.AddMcpSqlServer(stdio.Configuration).WithStdioServerTransport();
    await stdio.Build().RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.UseUtcTimestamp = true);
builder.Services.AddMcpSqlServer(builder.Configuration).WithHttpTransport();
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver");

var app = builder.Build();
app.Use(Program.CheckOriginAsync);
app.MapMcp("/mcp");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
await app.RunAsync();

public partial class Program
{
    internal static Task CheckOriginAsync(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Headers.TryGetValue("Origin", out var values))
        {
            return next(context);
        }

        var origin = values.Count == 1 ? values[0] : null;
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && uri.Host is "localhost" or "127.0.0.1" or "[::1]")
        {
            var address = $"{uri.Scheme}://{uri.Host}";
            if (string.Equals(origin, address, StringComparison.OrdinalIgnoreCase)
                || string.Equals(origin, $"{address}:{uri.Port}", StringComparison.OrdinalIgnoreCase))
            {
                return next(context);
            }
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
