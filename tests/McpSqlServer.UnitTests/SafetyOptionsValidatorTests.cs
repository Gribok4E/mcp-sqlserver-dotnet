using McpSqlServer.Configuration;

namespace McpSqlServer.UnitTests;

public sealed class SafetyOptionsValidatorTests
{
    private readonly SafetyOptionsValidator _validator = new();

    [Fact]
    public void The_default_test_options_are_valid()
    {
        Assert.True(_validator.Validate(null, TestPolicy.Options()).Succeeded);
    }

    [Fact]
    public void An_empty_schema_list_is_refused()
    {
        var options = TestPolicy.Options();
        options.AllowedSchemas = [];

        Assert.Contains("at least one schema", Failure(options));
    }

    [Theory]
    [InlineData("sys")]
    [InlineData("information_schema")]
    public void A_system_schema_is_refused(string schema)
    {
        var options = TestPolicy.Options();
        options.AllowedSchemas.Add(schema);

        Assert.Contains("system schema", Failure(options));
    }

    [Theory]
    [InlineData("rental; DROP TABLE x")]
    [InlineData("[rental]")]
    [InlineData("")]
    public void A_schema_name_that_is_not_a_plain_identifier_is_refused(string schema)
    {
        var options = TestPolicy.Options();
        options.AllowedSchemas.Add(schema);

        Assert.Contains("invalid schema name", Failure(options));
    }

    [Theory]
    [InlineData("Email")]
    [InlineData("Customers.Email")]
    [InlineData("db.crm.Customers.Email")]
    [InlineData("crm.Customers.")]
    public void A_denied_column_that_is_not_schema_table_column_is_refused(string column)
    {
        var options = TestPolicy.Options();
        options.DeniedColumns.Add(column);

        Assert.Contains("schema.table.column", Failure(options));
    }

    [Fact]
    public void Page_sizes_must_fit_into_each_other()
    {
        var options = TestPolicy.Options();
        options.DefaultPageSize = 300;
        options.MaxPageSize = 200;
        options.MaxRows = 100;

        var failure = Failure(options);

        Assert.Contains("DefaultPageSize", failure);
        Assert.Contains("MaxRows", failure);
    }

    private string Failure(SafetyOptions options)
    {
        var result = _validator.Validate(null, options);
        Assert.True(result.Failed);
        return result.FailureMessage;
    }
}
