using McpSqlServer.Configuration;

namespace McpSqlServer.UnitTests;

public sealed class AccessPolicyTests
{
    private readonly AccessPolicy _policy = new(Microsoft.Extensions.Options.Options.Create(TestPolicy.Options()));

    [Theory]
    [InlineData("rental", true)]
    [InlineData("RENTAL", true)]
    [InlineData("crm", true)]
    [InlineData("hr", false)]
    [InlineData("sys", false)]
    [InlineData("", false)]
    public void Only_listed_schemas_are_allowed(string schema, bool expected)
    {
        Assert.Equal(expected, _policy.IsSchemaAllowed(schema));
    }

    [Fact]
    public void Denied_columns_are_found_without_case()
    {
        var denied = _policy.DeniedColumnsOf("CRM", "customers");

        Assert.Equal(2, denied.Count);
        Assert.Contains("EMAIL", denied);
        Assert.Contains("phone", denied);
    }

    [Fact]
    public void A_table_without_denied_columns_has_an_empty_set()
    {
        Assert.Empty(_policy.DeniedColumnsOf("rental", "Stations"));
    }
}
