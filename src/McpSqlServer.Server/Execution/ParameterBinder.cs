using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace McpSqlServer.Execution;

/// <summary>Turns the JSON parameters of a tool call into typed SQL parameters. Values are never put into the SQL text.</summary>
internal static partial class ParameterBinder
{
    public const int MaxParameters = 50;

    /// <summary>Returns null when all parameters were added, or the message that says which one is wrong.</summary>
    public static string? Bind(SqlCommand command, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        if (parameters is null)
        {
            return null;
        }

        if (parameters.Count > MaxParameters)
        {
            return $"At most {MaxParameters} parameters are allowed.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in parameters)
        {
            var name = key.StartsWith('@') ? key : "@" + key;
            if (!NamePattern().IsMatch(name))
            {
                return $"Parameter name '{key}' is not valid. Use letters, digits and underscore, at most 64 characters.";
            }

            if (!names.Add(name))
            {
                return $"Parameter '{key}' is given twice.";
            }

            if (Create(name, value) is not { } parameter)
            {
                return $"Parameter '{key}' must be a string, a number, true, false or null.";
            }

            command.Parameters.Add(parameter);
        }

        return null;
    }

    /// <summary>Writes a DECLARE line for the parameters. It holds only checked names and fixed type names, never a value.</summary>
    public static string Declare(SqlParameterCollection parameters)
    {
        if (parameters.Count == 0)
        {
            return string.Empty;
        }

        var declarations = parameters.Cast<SqlParameter>().Select(parameter => parameter.SqlDbType switch
        {
            SqlDbType.Int => $"{parameter.ParameterName} int",
            SqlDbType.BigInt => $"{parameter.ParameterName} bigint",
            SqlDbType.Decimal => $"{parameter.ParameterName} decimal(38,{parameter.Scale.ToString(CultureInfo.InvariantCulture)})",
            SqlDbType.Float => $"{parameter.ParameterName} float",
            SqlDbType.Bit => $"{parameter.ParameterName} bit",
            _ => $"{parameter.ParameterName} nvarchar({(parameter.Size == -1 ? "max" : "4000")})",
        });

        return $"DECLARE {string.Join(", ", declarations)};\n";
    }

    private static SqlParameter? Create(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => Text(name, value.GetString()!),
        JsonValueKind.Number when value.TryGetInt32(out var small) => new SqlParameter(name, SqlDbType.Int) { Value = small },
        JsonValueKind.Number when value.TryGetInt64(out var integer) => new SqlParameter(name, SqlDbType.BigInt) { Value = integer },
        JsonValueKind.Number when value.TryGetDecimal(out var number) => Number(name, number),
        JsonValueKind.Number => new SqlParameter(name, SqlDbType.Float) { Value = value.GetDouble() },
        JsonValueKind.True => new SqlParameter(name, SqlDbType.Bit) { Value = true },
        JsonValueKind.False => new SqlParameter(name, SqlDbType.Bit) { Value = false },
        JsonValueKind.Null => new SqlParameter(name, SqlDbType.NVarChar, 4000) { Value = DBNull.Value },
        _ => null,
    };

    private static SqlParameter Text(string name, string text) =>
        new(name, SqlDbType.NVarChar, text.Length <= 4000 ? 4000 : -1) { Value = text };

    private static SqlParameter Number(string name, decimal number) =>
        new(name, SqlDbType.Decimal) { Value = number, Precision = 38, Scale = (byte)Math.Min(number.Scale, (byte)28) };

    [GeneratedRegex(@"\A@[A-Za-z_][A-Za-z0-9_]{0,63}\z")]
    private static partial Regex NamePattern();
}
