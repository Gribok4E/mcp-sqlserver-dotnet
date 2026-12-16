using McpSqlServer.Configuration;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace McpSqlServer.Execution;

/// <inheritdoc />
internal sealed class SqlConnectionFactory(IOptions<SqlServerOptions> options) : ISqlConnectionFactory
{
    private readonly string _connectionString = new SqlConnectionStringBuilder(options.Value.ConnectionString)
    {
        ApplicationName = "mcp-sqlserver-dotnet",
    }.ConnectionString;

    public async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
