using McpSqlServer.Execution;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace McpSqlServer.Health;

/// <summary>Ready means the configured login can open a connection and run a query.</summary>
internal sealed partial class SqlServerHealthCheck(ISqlConnectionFactory connections, ILogger<SqlServerHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await connections.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("SELECT 1", connection) { CommandTimeout = 5 };
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            LogNotReady(logger, exception.Message);
            return HealthCheckResult.Unhealthy("SQL Server is not reachable.");
        }
    }

    [LoggerMessage(EventId = 3000, Level = LogLevel.Warning, Message = "SQL Server is not reachable: {Detail}")]
    private static partial void LogNotReady(ILogger logger, string detail);
}
