using System.Data.SqlTypes;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

namespace McpSqlServer.Execution;

/// <summary>Converts one cell of a result row to a JSON value of a fixed shape for its SQL type.</summary>
/// <remarks>
/// The reader must be opened with sequential access. Text and binary values are read only up to the cell limit,
/// so a very large value is never loaded into memory.
/// </remarks>
internal sealed class CellConverter(int maxCharacters)
{
    public const string Mask = "***";

    public const string Unsupported = "<unsupported type>";

    private const string CutMark = "...";

    private readonly char[] _text = new char[maxCharacters + 1];
    private readonly byte[] _bytes = new byte[(maxCharacters / 2) + 1];

    /// <summary>How many values were cut so far.</summary>
    public int Truncated { get; private set; }

    /// <summary>How many characters of text and binary values were produced so far.</summary>
    public long Characters { get; private set; }

    /// <summary>User-defined CLR types such as <c>geography</c> have a dotted type name and are not read.</summary>
    public static bool IsSupported(string sqlType) => !sqlType.Contains('.');

    public JsonNode? Read(SqlDataReader reader, int ordinal, string sqlType)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var type = reader.GetFieldType(ordinal);
        if (type == typeof(string))
        {
            return JsonValue.Create(ReadText(reader, ordinal));
        }

        if (type == typeof(byte[]))
        {
            return JsonValue.Create(ReadBinary(reader, ordinal));
        }

        if (sqlType is "money" or "smallmoney")
        {
            return JsonValue.Create(reader.GetDecimal(ordinal));
        }

        if (type == typeof(decimal))
        {
            return ReadDecimal(reader.GetSqlDecimal(ordinal));
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            bool flag => JsonValue.Create(flag),
            byte or short or int or long => JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture)),
            float number => JsonValue.Create(number),
            double number => JsonValue.Create(number),
            DateTime date when sqlType == "date" => JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            DateTime date => JsonValue.Create(date.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)),
            DateTimeOffset date => JsonValue.Create(date.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture)),
            TimeSpan time => JsonValue.Create(time.ToString("c", CultureInfo.InvariantCulture)),
            Guid id => JsonValue.Create(id.ToString()),
            _ => JsonValue.Create(Count(Cut(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty))),
        };
    }

    /// <summary>SQL Server holds 38 digits and <see cref="decimal"/> about 28, so a longer number is written from its text.</summary>
    private static JsonNode? ReadDecimal(SqlDecimal number) =>
        number.Precision <= 28 ? JsonValue.Create(number.Value) : JsonNode.Parse(number.ToString());

    private string ReadText(SqlDataReader reader, int ordinal)
    {
        var read = 0;
        while (read < _text.Length)
        {
            var count = (int)reader.GetChars(ordinal, read, _text, read, _text.Length - read);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        return Count(Cut(new string(_text, 0, read)));
    }

    private string ReadBinary(SqlDataReader reader, int ordinal)
    {
        var read = 0;
        while (read < _bytes.Length)
        {
            var count = (int)reader.GetBytes(ordinal, read, _bytes, read, _bytes.Length - read);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        var cut = read == _bytes.Length;
        if (cut)
        {
            Truncated++;
        }

        return Count("0x" + Convert.ToHexString(_bytes, 0, cut ? read - 1 : read) + (cut ? CutMark : string.Empty));
    }

    private string Cut(string text)
    {
        if (text.Length <= maxCharacters)
        {
            return text;
        }

        Truncated++;
        return text[..maxCharacters] + CutMark;
    }

    private string Count(string text)
    {
        Characters += text.Length;
        return text;
    }
}
