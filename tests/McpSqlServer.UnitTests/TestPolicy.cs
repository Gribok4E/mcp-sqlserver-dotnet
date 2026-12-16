using McpSqlServer.Configuration;
using McpSqlServer.Validation;

namespace McpSqlServer.UnitTests;

internal static class TestPolicy
{
    public static SafetyOptions Options() => new()
    {
        AllowedSchemas = ["rental", "crm"],
        DeniedColumns = ["crm.Customers.Email", "crm.Customers.Phone"],
    };

    public static StatementValidator Validator(SafetyOptions? options = null)
    {
        var wrapped = Microsoft.Extensions.Options.Options.Create(options ?? Options());
        return new StatementValidator(new AccessPolicy(wrapped), wrapped);
    }
}
