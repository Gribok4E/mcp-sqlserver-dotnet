using Microsoft.Data.SqlClient;

namespace McpSqlServer.Configuration;

internal static class SqlServerOptionsRules
{
    public static bool IsParsable(SqlServerOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return true;
        }

        try
        {
            _ = new SqlConnectionStringBuilder(options.ConnectionString);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or KeyNotFoundException)
        {
            return false;
        }
    }
}
