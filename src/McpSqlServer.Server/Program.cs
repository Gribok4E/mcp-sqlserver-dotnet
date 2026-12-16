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
app.MapMcp("/mcp");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
await app.RunAsync();

public partial class Program;
