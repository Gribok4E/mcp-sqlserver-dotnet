using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace McpSqlServer.Configuration;

/// <summary>Checks the rules of <see cref="SafetyOptions"/> that data annotations cannot express.</summary>
internal sealed partial class SafetyOptionsValidator : IValidateOptions<SafetyOptions>
{
    private static readonly string[] SystemSchemas = ["sys", "INFORMATION_SCHEMA"];

    public ValidateOptionsResult Validate(string? name, SafetyOptions options)
    {
        var errors = new List<string>();

        if (options.AllowedSchemas.Count == 0)
        {
            errors.Add("Safety:AllowedSchemas must name at least one schema.");
        }

        foreach (var schema in options.AllowedSchemas)
        {
            if (!IdentifierPattern().IsMatch(schema))
            {
                errors.Add($"Safety:AllowedSchemas has an invalid schema name '{schema}'.");
            }
            else if (SystemSchemas.Contains(schema, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"Safety:AllowedSchemas must not contain the system schema '{schema}'.");
            }
        }

        foreach (var column in options.DeniedColumns)
        {
            if (!DeniedColumnPattern().IsMatch(column))
            {
                errors.Add($"Safety:DeniedColumns entry '{column}' must look like schema.table.column.");
            }
        }

        if (options.DefaultPageSize > options.MaxPageSize)
        {
            errors.Add("Safety:DefaultPageSize must not be greater than Safety:MaxPageSize.");
        }

        if (options.MaxPageSize > options.MaxRows)
        {
            errors.Add("Safety:MaxPageSize must not be greater than Safety:MaxRows.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]{0,127}\z")]
    private static partial Regex IdentifierPattern();

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]{0,127}(\.[A-Za-z_][A-Za-z0-9_]{0,127}){2}\z")]
    private static partial Regex DeniedColumnPattern();
}
