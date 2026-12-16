using System.Text.Json.Nodes;

namespace McpSqlServer.Tools;

public sealed record SchemaInfo(string Name, int Tables, int Views);

public sealed record SchemaList(IReadOnlyList<SchemaInfo> Schemas);

/// <param name="Kind"><c>table</c> or <c>view</c>.</param>
/// <param name="ApproximateRows">Row count from the catalog, or null for a view.</param>
public sealed record TableInfo(string Schema, string Name, string Kind, long? ApproximateRows);

/// <param name="NextOffset">The offset of the next page, or null when this is the last page.</param>
public sealed record TableList(IReadOnlyList<TableInfo> Tables, int Offset, int? NextOffset);

/// <param name="Masked">True when the values of this column are replaced before they leave the server.</param>
public sealed record ColumnInfo(string Name, string Type, bool Nullable, bool Identity, bool Computed, bool PrimaryKey, bool Masked);

public sealed record IndexInfo(string Name, string Kind, bool Unique, bool PrimaryKey, IReadOnlyList<string> Columns, IReadOnlyList<string> IncludedColumns);

public sealed record ForeignKeyInfo(string Name, IReadOnlyList<string> Columns, string ReferencedTable, IReadOnlyList<string> ReferencedColumns);

public sealed record TableDescription(
    string Schema,
    string Name,
    string Kind,
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<IndexInfo> Indexes,
    IReadOnlyList<ForeignKeyInfo> ForeignKeys);

public sealed record ResultColumn(string Name, string Type, bool Masked);

/// <summary>One page of a query result. Each row is an array with one value for each column, in column order.</summary>
/// <param name="NextOffset">The offset of the next page, or null when there are no more rows to read.</param>
/// <param name="RowLimitReached">True when the query has more rows than the server lets one query return.</param>
/// <param name="TruncatedCells">How many text or binary values on this page were cut.</param>
public sealed record QueryResult(
    IReadOnlyList<ResultColumn> Columns,
    IReadOnlyList<IReadOnlyList<JsonNode?>> Rows,
    int RowCount,
    int Offset,
    int? NextOffset,
    bool RowLimitReached,
    int TruncatedCells);

/// <param name="Depth">0 for the root operator, plus one for each level below it.</param>
/// <param name="Object">The table and index the operator reads, when it reads one.</param>
public sealed record PlanOperator(int Depth, string Operator, string? LogicalOperation, string? Object, double EstimatedRows, double EstimatedCost);

public sealed record MissingIndex(string Table, double Impact, IReadOnlyList<string> EqualityColumns, IReadOnlyList<string> InequalityColumns, IReadOnlyList<string> IncludedColumns);

/// <summary>The estimated plan of a query. The query itself is not run.</summary>
public sealed record QueryPlan(
    double EstimatedCost,
    double EstimatedRows,
    IReadOnlyList<PlanOperator> Operators,
    IReadOnlyList<MissingIndex> MissingIndexes,
    IReadOnlyList<string> Warnings);
