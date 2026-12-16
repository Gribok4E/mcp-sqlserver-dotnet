using Microsoft.Extensions.Options;

namespace McpSqlServer.IntegrationTests;

public sealed class StartupTests(SqlServerFixture sql)
{
    [Theory]
    [InlineData("ConnectionStrings:SqlServer", "", "ConnectionStrings:SqlServer is required")]
    [InlineData("ConnectionStrings:SqlServer", "Nonsense=1", "not a valid SQL Server connection string")]
    [InlineData("Safety:AllowedSchemas:0", "sys", "system schema")]
    [InlineData("Safety:AllowedSchemas:1", "crm; DROP", "invalid schema name")]
    [InlineData("Safety:DeniedColumns:0", "Email", "schema.table.column")]
    [InlineData("Safety:MaxRows", "0", "MaxRows")]
    [InlineData("Safety:CommandTimeoutSeconds", "0", "CommandTimeoutSeconds")]
    [InlineData("Safety:CommandTimeoutSeconds", "100000", "CommandTimeoutSeconds")]
    [InlineData("Safety:MaxPageSize", "5000", "MaxPageSize")]
    [InlineData("Safety:DefaultPageSize", "500", "DefaultPageSize")]
    [InlineData("Safety:MaxResponseCharacters", "10", "MaxResponseCharacters")]
    public async Task A_bad_setting_stops_the_start(string key, string value, string expected)
    {
        await using var app = new McpApp(sql.ReaderConnectionString).With(key, value);

        var exception = Assert.Throws<OptionsValidationException>(() => app.CreateClient());

        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public async Task No_schema_is_allowed_until_the_operator_lists_one()
    {
        await using var app = new McpApp(sql.ReaderConnectionString)
            .Without("Safety:AllowedSchemas:0")
            .Without("Safety:AllowedSchemas:1");

        var exception = Assert.Throws<OptionsValidationException>(() => app.CreateClient());

        Assert.Contains("at least one schema", exception.Message);
    }
}
