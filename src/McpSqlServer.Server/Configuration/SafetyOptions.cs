using System.ComponentModel.DataAnnotations;

namespace McpSqlServer.Configuration;

/// <summary>Limits and access rules that the server enforces on every tool call.</summary>
public sealed class SafetyOptions
{
    public const string SectionName = "Safety";

    /// <summary>Schemas that tools may read. Everything else is rejected.</summary>
    public List<string> AllowedSchemas { get; set; } = [];

    /// <summary>Columns that are never returned in clear text, written as <c>schema.table.column</c>.</summary>
    public List<string> DeniedColumns { get; set; } = [];

    /// <summary>The most rows one query can return over all its pages.</summary>
    [Range(1, 100_000)]
    public int MaxRows { get; set; } = 1000;

    [Range(1, 1000)]
    public int DefaultPageSize { get; set; } = 50;

    [Range(1, 1000)]
    public int MaxPageSize { get; set; } = 200;

    [Range(1, 600)]
    public int CommandTimeoutSeconds { get; set; } = 15;

    /// <summary>The longest statement text, in characters, that the validator accepts.</summary>
    [Range(1, 100_000)]
    public int MaxStatementLength { get; set; } = 8000;

    /// <summary>Longer text and binary cells are cut to this many characters.</summary>
    [Range(16, 100_000)]
    public int MaxCellCharacters { get; set; } = 1000;

    /// <summary>A page ends early when its text and binary values together pass this many characters.</summary>
    [Range(1000, 10_000_000)]
    public int MaxResponseCharacters { get; set; } = 200_000;
}
