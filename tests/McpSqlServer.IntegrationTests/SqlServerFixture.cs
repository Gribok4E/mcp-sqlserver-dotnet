using System.Text.RegularExpressions;
using McpSqlServer.IntegrationTests;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(SqlServerFixture))]

namespace McpSqlServer.IntegrationTests;

/// <summary>One real SQL Server for all tests, seeded with the same script as the Docker Compose stack.</summary>
public sealed partial class SqlServerFixture : IAsyncLifetime
{
    private const string ReaderPassword = "Reader_for_tests_0nly";

    private readonly MsSqlContainer _container = new MsSqlBuilder(ComposeImage()).Build();

    /// <summary>The login that owns everything. Tests use it to prove that a layer works without the read-only login.</summary>
    public string AdminConnectionString { get; private set; } = string.Empty;

    /// <summary>The read-only login that the seed script creates.</summary>
    public string ReaderConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        var master = new SqlConnectionStringBuilder(_container.GetConnectionString());
        await RunSeedAsync(master.ConnectionString);

        AdminConnectionString = new SqlConnectionStringBuilder(master.ConnectionString) { InitialCatalog = "HarborBikes" }.ConnectionString;
        ReaderConnectionString = new SqlConnectionStringBuilder(AdminConnectionString) { UserID = "mcp_reader", Password = ReaderPassword }.ConnectionString;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new SqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The image tag is read from the compose file, so the tests and the stack always use the same server version.</summary>
    private static string ComposeImage()
    {
        var compose = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docker-compose.yml"));
        return ImageLine().Match(compose).Groups[1].Value;
    }

    private static async Task RunSeedAsync(string connectionString)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "seed.sql"));
        script = script.Replace("$(ReaderPassword)", ReaderPassword, StringComparison.Ordinal);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var batch in BatchSeparator().Split(script).Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync();
        }
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex BatchSeparator();

    [GeneratedRegex(@"image:\s*(mcr\.microsoft\.com/mssql/server:\S+)")]
    private static partial Regex ImageLine();
}
