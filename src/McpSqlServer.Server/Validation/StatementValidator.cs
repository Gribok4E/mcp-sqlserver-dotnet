using McpSqlServer.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace McpSqlServer.Validation;

/// <inheritdoc />
/// <remarks>
/// The statement is parsed with the SQL Server parser, never matched with text patterns.
/// Table sources are checked against a list of allowed kinds, so a new kind is refused until it is added.
/// </remarks>
internal sealed class StatementValidator(IAccessPolicy policy, IOptions<SafetyOptions> options) : IStatementValidator
{
    public ValidationResult Validate(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return ValidationResult.Rejected(RejectionReason.EmptyStatement, "The statement is empty.", string.Empty);
        }

        if (sql.Length > options.Value.MaxStatementLength)
        {
            return ValidationResult.Rejected(
                RejectionReason.StatementTooLong,
                $"The statement is longer than {options.Value.MaxStatementLength} characters.",
                $"<statement of {sql.Length} characters>");
        }

        var normalized = StatementNormalizer.Normalize(sql);
        ValidationResult Rejected(RejectionReason reason, string message) => ValidationResult.Rejected(reason, message, normalized);

        var parser = new TSql160Parser(initialQuotedIdentifiers: true);
        using var reader = new StringReader(sql);
        var script = parser.Parse(reader, out var errors) as TSqlScript;

        if (errors.Count > 0 || script is null)
        {
            var first = errors.FirstOrDefault();
            var detail = first is null ? "The statement cannot be parsed." : $"Line {first.Line}, column {first.Column}: {first.Message}";
            return Rejected(RejectionReason.ParseError, detail);
        }

        if (script.Batches.Count > 1 || script.ScriptTokenStream.Any(token => token.TokenType == TSqlTokenType.Go))
        {
            return Rejected(RejectionReason.MultipleBatches, "Only one batch is allowed. Remove the GO separator.");
        }

        var statements = script.Batches.SelectMany(batch => batch.Statements).ToList();
        if (statements.Count == 0)
        {
            return Rejected(RejectionReason.EmptyStatement, "The statement is empty.");
        }

        if (statements.Count > 1)
        {
            return Rejected(RejectionReason.MultipleStatements, $"Only one statement is allowed. Found {statements.Count}.");
        }

        if (statements[0] is not SelectStatement select)
        {
            var kind = statements[0].GetType().Name.Replace("Statement", string.Empty, StringComparison.Ordinal);
            return Rejected(RejectionReason.NotASelect, $"Only a single SELECT statement is allowed. Found: {kind}.");
        }

        if (select.Into is not null)
        {
            return Rejected(RejectionReason.SelectInto, "SELECT INTO creates a table and is not allowed.");
        }

        var with = select.WithCtesAndXmlNamespaces;
        if (with?.XmlNamespaces is not null)
        {
            return Rejected(RejectionReason.UnsupportedClause, "WITH XMLNAMESPACES is not allowed.");
        }

        var visitor = new SelectRulesVisitor(policy, CteOrder(with));
        select.Accept(visitor);
        if (visitor.Reason is { } reason)
        {
            return Rejected(reason, visitor.Message!);
        }

        return CheckDeniedColumns(select, visitor, out var masked) is { } denied
            ? Rejected(denied.Reason, denied.Message)
            : ValidationResult.Accepted(new ValidatedStatement(sql, normalized, masked));
    }

    private static Dictionary<string, int> CteOrder(WithCtesAndXmlNamespaces? with)
    {
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (with is not null)
        {
            for (var i = 0; i < with.CommonTableExpressions.Count; i++)
            {
                order.TryAdd(with.CommonTableExpressions[i].ExpressionName.Value, i);
            }
        }

        return order;
    }

    /// <summary>
    /// A masked column may appear only as a plain, not renamed column of the outer SELECT, or through its <c>*</c>.
    /// Then its value never reaches a filter, an expression or another name, and it can be masked by name in the result.
    /// </summary>
    private (RejectionReason Reason, string Message)? CheckDeniedColumns(SelectStatement select, SelectRulesVisitor visitor, out HashSet<string> masked)
    {
        masked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var denied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (schema, table) in visitor.Tables)
        {
            denied.UnionWith(policy.DeniedColumnsOf(schema, table));
        }

        if (denied.Count == 0)
        {
            return null;
        }

        if (visitor.HasPivot)
        {
            return (RejectionReason.DeniedColumn, "PIVOT and UNPIVOT are not allowed when a table with masked columns is read.");
        }

        var outer = OuterSelect(select.QueryExpression);
        var outerColumns = new HashSet<ColumnReferenceExpression>(ReferenceEqualityComparer.Instance);
        var outerStars = new HashSet<SelectStarExpression>(ReferenceEqualityComparer.Instance);
        foreach (var element in outer?.SelectElements ?? [])
        {
            switch (element)
            {
                case SelectStarExpression star:
                    outerStars.Add(star);
                    break;
                case SelectScalarExpression { ColumnName: null, Expression: ColumnReferenceExpression { Collation: null } column }:
                    outerColumns.Add(column);
                    break;
            }
        }

        foreach (var column in visitor.Columns)
        {
            var name = column.MultiPartIdentifier.Identifiers[^1].Value;
            if (!denied.Contains(name))
            {
                continue;
            }

            if (!outerColumns.Contains(column))
            {
                return (RejectionReason.DeniedColumn,
                    $"Column '{name}' is masked. It can only be selected as a plain column of the outer SELECT, without an alias or COLLATE. " +
                    "It cannot be used in an expression, filter, join, grouping, ordering, subquery or set operation.");
            }

            masked.Add(name);
        }

        foreach (var star in visitor.Stars)
        {
            if (!outerStars.Contains(star))
            {
                return (RejectionReason.DeniedColumn,
                    "SELECT * is only allowed in the outer SELECT when a table with masked columns is read. List the columns in subqueries and set operations.");
            }

            masked.UnionWith(denied);
        }

        if (masked.Count > 0 && outer?.UniqueRowFilter == UniqueRowFilter.Distinct)
        {
            return (RejectionReason.DeniedColumn, "DISTINCT is not allowed together with a masked column, because it compares the hidden values.");
        }

        if (visitor.HasWildcardInFunction)
        {
            return (RejectionReason.DeniedColumn, "A function over * is not allowed when a table with masked columns is read.");
        }

        if (visitor.HasOrderByPosition)
        {
            return (RejectionReason.OrderByPosition, "ORDER BY a position or a constant is not allowed when a table with masked columns is read. Name the column.");
        }

        return null;
    }

    private static QuerySpecification? OuterSelect(QueryExpression expression)
    {
        while (expression is QueryParenthesisExpression parenthesis)
        {
            expression = parenthesis.QueryExpression;
        }

        return expression as QuerySpecification;
    }
}
