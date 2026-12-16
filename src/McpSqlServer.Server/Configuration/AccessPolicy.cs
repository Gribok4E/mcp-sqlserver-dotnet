using Microsoft.Extensions.Options;

namespace McpSqlServer.Configuration;

/// <summary>Answers which schemas may be read and which columns must be masked.</summary>
public interface IAccessPolicy
{
    IReadOnlyCollection<string> AllowedSchemas { get; }

    bool IsSchemaAllowed(string schema);

    /// <summary>Returns the masked column names of one table. The set is empty when the table has none.</summary>
    IReadOnlySet<string> DeniedColumnsOf(string schema, string table);
}

/// <inheritdoc />
/// <remarks>All names are compared without case, so a case-sensitive database is only blocked more, never less.</remarks>
internal sealed class AccessPolicy : IAccessPolicy
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private readonly HashSet<string> _allowedSchemas;
    private readonly Dictionary<string, HashSet<string>> _deniedColumns = new(StringComparer.OrdinalIgnoreCase);

    public AccessPolicy(IOptions<SafetyOptions> options)
    {
        _allowedSchemas = new HashSet<string>(options.Value.AllowedSchemas, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in options.Value.DeniedColumns)
        {
            var parts = entry.Split('.');
            var key = Key(parts[0], parts[1]);
            if (!_deniedColumns.TryGetValue(key, out var columns))
            {
                columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _deniedColumns[key] = columns;
            }

            columns.Add(parts[2]);
        }
    }

    public IReadOnlyCollection<string> AllowedSchemas => _allowedSchemas;

    public bool IsSchemaAllowed(string schema) => _allowedSchemas.Contains(schema);

    public IReadOnlySet<string> DeniedColumnsOf(string schema, string table) =>
        _deniedColumns.TryGetValue(Key(schema, table), out var columns) ? columns : None;

    private static string Key(string schema, string table) => $"{schema}.{table}";
}
