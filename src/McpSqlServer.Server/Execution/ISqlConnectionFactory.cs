using Microsoft.Data.SqlClient;

namespace McpSqlServer.Execution;

public interface ISqlConnectionFactory
{
    /// <summary>Opens a connection with the configured login.</summary>
    Task<SqlConnection> OpenAsync(CancellationToken cancellationToken);
}
