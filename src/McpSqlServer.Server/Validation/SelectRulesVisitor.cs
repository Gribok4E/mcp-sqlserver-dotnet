using System.Text.RegularExpressions;
using McpSqlServer.Configuration;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace McpSqlServer.Validation;

/// <summary>Walks one SELECT statement and records the first rule it breaks, plus what it reads.</summary>
internal sealed partial class SelectRulesVisitor(IAccessPolicy policy, IReadOnlyDictionary<string, int> cteOrder) : TSqlFragmentVisitor
{
    private static readonly HashSet<string> AllowedTableFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "STRING_SPLIT",
        "GENERATE_SERIES",
    };

    private static readonly HashSet<TableHintKind> AllowedTableHints =
    [
        TableHintKind.NoLock,
        TableHintKind.ReadUncommitted,
        TableHintKind.ReadCommitted,
        TableHintKind.ReadPast,
    ];

    private static readonly HashSet<OptimizerHintKind> AllowedQueryHints =
    [
        OptimizerHintKind.MaxRecursion,
        OptimizerHintKind.Recompile,
    ];

    private int _visibleCtes = int.MaxValue;

    public RejectionReason? Reason { get; private set; }

    public string? Message { get; private set; }

    public HashSet<(string Schema, string Table)> Tables { get; } = [];

    public List<ColumnReferenceExpression> Columns { get; } = [];

    public List<SelectStarExpression> Stars { get; } = [];

    public bool HasWildcardInFunction { get; private set; }

    public bool HasOrderByPosition { get; private set; }

    public bool HasPivot { get; private set; }

    #region Table sources

    public override void ExplicitVisit(CommonTableExpression node)
    {
        var previous = _visibleCtes;
        _visibleCtes = cteOrder.GetValueOrDefault(node.ExpressionName.Value, int.MaxValue);
        base.ExplicitVisit(node);
        _visibleCtes = previous;
    }

    public override void Visit(TableReference node)
    {
        switch (node)
        {
            case NamedTableReference named:
                CheckNamedTable(named);
                break;
            case QualifiedJoin or UnqualifiedJoin or JoinParenthesisTableReference:
            case QueryDerivedTable or InlineDerivedTable:
            case OpenJsonTableReference:
                break;
            case PivotedTableReference or UnpivotedTableReference:
                HasPivot = true;
                break;
            case GlobalFunctionTableReference function when AllowedTableFunctions.Contains(function.Name.Value):
                break;
            case OpenRowsetTableReference or BulkOpenRowset or InternalOpenRowset:
                Reject(RejectionReason.Openrowset, "OPENROWSET is not allowed.");
                break;
            case OpenQueryTableReference:
                Reject(RejectionReason.LinkedServer, "OPENQUERY and linked servers are not allowed.");
                break;
            case AdHocTableReference:
                Reject(RejectionReason.ExternalDataSource, "OPENDATASOURCE is not allowed.");
                break;
            case SchemaObjectFunctionTableReference:
                Reject(RejectionReason.UserFunction, "User-defined functions are not allowed.");
                break;
            default:
                Reject(RejectionReason.TableSourceNotAllowed, $"This table source is not allowed: {KindOf(node)}.");
                break;
        }
    }

    public override void Visit(SchemaObjectName node)
    {
        if (node.ServerIdentifier is not null)
        {
            Reject(RejectionReason.LinkedServer, "Four-part names and linked servers are not allowed.");
        }
        else if (node.DatabaseIdentifier is not null)
        {
            Reject(RejectionReason.CrossDatabase, "Three-part names are not allowed. Use schema.table.");
        }
    }

    public override void Visit(TableHint node)
    {
        if (!AllowedTableHints.Contains(node.HintKind))
        {
            Reject(RejectionReason.TableHint, $"The table hint {node.HintKind} is not allowed.");
        }
    }

    public override void Visit(OptimizerHint node)
    {
        if (!AllowedQueryHints.Contains(node.HintKind))
        {
            Reject(RejectionReason.QueryHint, $"The query hint {node.HintKind} is not allowed. Only MAXRECURSION and RECOMPILE are.");
        }
    }

    private void CheckNamedTable(NamedTableReference named)
    {
        var name = named.SchemaObject;
        if (name.ServerIdentifier is not null || name.DatabaseIdentifier is not null)
        {
            return;
        }

        var table = name.BaseIdentifier.Value;
        if (name.SchemaIdentifier is null)
        {
            if (!cteOrder.TryGetValue(table, out var index) || index > _visibleCtes)
            {
                Reject(RejectionReason.UnqualifiedTable, $"Table '{table}' must be written as schema.table.");
            }

            return;
        }

        var schema = name.SchemaIdentifier.Value;
        if (!policy.IsSchemaAllowed(schema))
        {
            Reject(RejectionReason.SchemaNotAllowed, $"Schema '{schema}' is not in the list of allowed schemas.");
            return;
        }

        Tables.Add((schema, table));
    }

    #endregion

    #region Expressions

    /// <summary>
    /// SQL Server treats some different spellings of a name as equal: a space at the end, wide letters, hidden characters.
    /// Only plain names are accepted, so a name the policy compares is the name the database resolves.
    /// </summary>
    public override void Visit(Identifier node)
    {
        if (!PlainIdentifier().IsMatch(node.Value))
        {
            Reject(RejectionReason.IdentifierNotAllowed, "Names may only use the letters A to Z, digits, _, @, # and $, also inside [ ] or quotes.");
        }
    }

    public override void Visit(FunctionCall node)
    {
        if (node.CallTarget is not null)
        {
            Reject(RejectionReason.UserFunction, "User-defined functions and method calls are not allowed.");
            return;
        }

        var name = node.FunctionName.Value;
        if (!BuiltInFunctions.IsAllowed(name))
        {
            Reject(RejectionReason.FunctionNotAllowed, $"The function {name} is not on the list of allowed functions.");
            return;
        }

        var isCount = name.Equals("COUNT", StringComparison.OrdinalIgnoreCase) || name.Equals("COUNT_BIG", StringComparison.OrdinalIgnoreCase);
        if (!isCount && node.Parameters.Any(parameter => parameter is ColumnReferenceExpression { ColumnType: ColumnType.Wildcard }))
        {
            HasWildcardInFunction = true;
        }
    }

    public override void Visit(GlobalVariableExpression node) =>
        Reject(RejectionReason.FunctionNotAllowed, $"The system variable {node.Name} is not allowed.");

    public override void Visit(ParameterlessCall node)
    {
        if (node.ParameterlessCallType != ParameterlessCallType.CurrentTimestamp)
        {
            Reject(RejectionReason.FunctionNotAllowed, $"The function {node.ParameterlessCallType} is not on the list of allowed functions.");
        }
    }

    public override void Visit(OdbcFunctionCall node) =>
        Reject(RejectionReason.FunctionNotAllowed, "ODBC escape functions are not allowed.");

    public override void Visit(FullTextPredicate node) =>
        Reject(RejectionReason.FunctionNotAllowed, "Full-text predicates (CONTAINS, FREETEXT) are not allowed.");

    public override void Visit(PartitionFunctionCall node) =>
        Reject(RejectionReason.FunctionNotAllowed, "$PARTITION is not allowed.");

    public override void Visit(NextValueForExpression node) =>
        Reject(RejectionReason.SequenceAccess, "NEXT VALUE FOR changes a sequence and is not allowed.");

    public override void Visit(SelectSetVariable node) =>
        Reject(RejectionReason.VariableAssignment, "Assigning a variable in a SELECT is not allowed.");

    public override void Visit(ForClause node) =>
        Reject(RejectionReason.UnsupportedClause, "The FOR clause (FOR XML, FOR JSON, FOR BROWSE) is not allowed.");

    public override void Visit(ColumnReferenceExpression node)
    {
        if (node.ColumnType == ColumnType.Regular && node.MultiPartIdentifier is not null)
        {
            Columns.Add(node);
        }
    }

    public override void Visit(SelectStarExpression node) => Stars.Add(node);

    public override void Visit(ExpressionWithSortOrder node)
    {
        var expression = node.Expression;
        while (true)
        {
            if (expression is ParenthesisExpression parenthesis)
            {
                expression = parenthesis.Expression;
            }
            else if (expression is UnaryExpression unary)
            {
                expression = unary.Expression;
            }
            else
            {
                break;
            }
        }

        if (expression is Literal)
        {
            HasOrderByPosition = true;
        }
    }

    #endregion

    private static string KindOf(TSqlFragment node) => node.GetType().Name.Replace("TableReference", string.Empty, StringComparison.Ordinal);

    [GeneratedRegex(@"\A[A-Za-z0-9_@#][A-Za-z0-9_@#$]{0,127}\z")]
    private static partial Regex PlainIdentifier();

    private void Reject(RejectionReason reason, string message)
    {
        if (Reason is null)
        {
            Reason = reason;
            Message = message;
        }
    }
}
