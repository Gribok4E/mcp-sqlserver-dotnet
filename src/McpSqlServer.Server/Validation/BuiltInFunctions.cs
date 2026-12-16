namespace McpSqlServer.Validation;

/// <summary>The built-in functions a statement may call. Functions that read metadata, logins or server state are not on it.</summary>
internal static class BuiltInFunctions
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "COUNT", "COUNT_BIG", "SUM", "AVG", "MIN", "MAX", "STDEV", "STDEVP", "VAR", "VARP", "STRING_AGG",
        "APPROX_COUNT_DISTINCT", "GROUPING", "GROUPING_ID", "CHECKSUM_AGG",

        "ROW_NUMBER", "RANK", "DENSE_RANK", "NTILE", "LAG", "LEAD", "FIRST_VALUE", "LAST_VALUE",
        "PERCENT_RANK", "CUME_DIST", "PERCENTILE_CONT", "PERCENTILE_DISC",

        "LEN", "DATALENGTH", "UPPER", "LOWER", "LTRIM", "RTRIM", "TRIM", "SUBSTRING", "REPLACE", "REPLICATE",
        "CHARINDEX", "PATINDEX", "CONCAT", "CONCAT_WS", "STUFF", "REVERSE", "FORMAT", "STR", "SPACE", "QUOTENAME",
        "STRING_ESCAPE", "TRANSLATE", "UNICODE", "ASCII", "CHAR", "NCHAR", "SOUNDEX", "DIFFERENCE",

        "GETDATE", "GETUTCDATE", "SYSDATETIME", "SYSUTCDATETIME", "SYSDATETIMEOFFSET", "DATEADD", "DATEDIFF",
        "DATEDIFF_BIG", "DATEPART", "DATENAME", "DATETRUNC", "DATE_BUCKET", "YEAR", "MONTH", "DAY", "EOMONTH",
        "DATEFROMPARTS", "DATETIMEFROMPARTS", "DATETIME2FROMPARTS", "TIMEFROMPARTS", "ISDATE", "SWITCHOFFSET",
        "TODATETIMEOFFSET",

        "ABS", "CEILING", "FLOOR", "ROUND", "POWER", "SQRT", "SQUARE", "SIGN", "EXP", "LOG", "LOG10", "PI", "RAND",
        "SIN", "COS", "TAN", "ASIN", "ACOS", "ATAN", "ATN2", "COT", "DEGREES", "RADIANS", "GREATEST", "LEAST",

        "ISNULL", "ISNUMERIC", "CHOOSE", "NEWID", "CHECKSUM", "BINARY_CHECKSUM",

        "ISJSON", "JSON_VALUE", "JSON_QUERY", "JSON_PATH_EXISTS", "JSON_OBJECT", "JSON_ARRAY",
    };

    public static bool IsAllowed(string name) => Allowed.Contains(name);
}
