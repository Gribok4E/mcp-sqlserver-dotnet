using System.Globalization;
using System.Xml.Linq;
using McpSqlServer.Tools;

namespace McpSqlServer.Execution;

/// <summary>Reduces a SQL Server showplan XML document to a short list of operators, missing indexes and warnings.</summary>
internal static class PlanParser
{
    public const int MaxOperators = 200;

    /// <summary>The warning added when the plan has more operators than the list holds.</summary>
    public const string OperatorsCut = "OperatorListCut";

    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";

    public static QueryPlan Parse(string xml)
    {
        var document = XDocument.Parse(xml);
        var statement = document.Descendants(Plan + "StmtSimple").FirstOrDefault(element => element.Element(Plan + "QueryPlan") is not null);
        var operators = new List<PlanOperator>();

        if (statement?.Descendants(Plan + "RelOp").FirstOrDefault() is { } root)
        {
            AddOperators(root, 0, operators);
        }

        var missing = document.Descendants(Plan + "MissingIndexGroup").Select(ReadMissingIndex).ToList();
        var warnings = document.Descendants(Plan + "Warnings")
            .SelectMany(element => element.Elements().Select(child => child.Name.LocalName)
                .Concat(element.Attributes().Where(attribute => attribute.Value == "true" || attribute.Value == "1").Select(attribute => attribute.Name.LocalName)))
            .Distinct()
            .ToList();
        if (statement is not null && statement.Descendants(Plan + "RelOp").Skip(MaxOperators).Any())
        {
            warnings.Add(OperatorsCut);
        }

        return new QueryPlan(
            Number(statement?.Attribute("StatementSubTreeCost")),
            Number(statement?.Attribute("StatementEstRows")),
            operators,
            missing,
            warnings);
    }

    private static void AddOperators(XElement relOp, int depth, List<PlanOperator> operators)
    {
        if (operators.Count >= MaxOperators)
        {
            return;
        }

        var body = relOp.Elements().FirstOrDefault(element => element.Name != Plan + "OutputList"
            && element.Name != Plan + "Warnings"
            && element.Name != Plan + "MemoryFractions"
            && element.Name != Plan + "RunTimeInformation");

        operators.Add(new PlanOperator(
            depth,
            relOp.Attribute("PhysicalOp")?.Value ?? "Unknown",
            relOp.Attribute("LogicalOp")?.Value,
            ObjectName(body?.Element(Plan + "Object")),
            Number(relOp.Attribute("EstimateRows")),
            Number(relOp.Attribute("EstimatedTotalSubtreeCost"))));

        foreach (var child in ChildOperators(body))
        {
            AddOperators(child, depth + 1, operators);
        }
    }

    private static IEnumerable<XElement> ChildOperators(XElement? element)
    {
        if (element is null)
        {
            yield break;
        }

        foreach (var child in element.Elements())
        {
            if (child.Name == Plan + "RelOp")
            {
                yield return child;
                continue;
            }

            foreach (var nested in ChildOperators(child))
            {
                yield return nested;
            }
        }
    }

    private static MissingIndex ReadMissingIndex(XElement group)
    {
        var index = group.Element(Plan + "MissingIndex");
        IReadOnlyList<string> Columns(string usage) => index?.Elements(Plan + "ColumnGroup")
            .Where(columnGroup => columnGroup.Attribute("Usage")?.Value == usage)
            .SelectMany(columnGroup => columnGroup.Elements(Plan + "Column"))
            .Select(column => Unquote(column.Attribute("Name")?.Value))
            .ToList() ?? [];

        var table = $"{Unquote(index?.Attribute("Schema")?.Value)}.{Unquote(index?.Attribute("Table")?.Value)}";
        return new MissingIndex(table, Number(group.Attribute("Impact")), Columns("EQUALITY"), Columns("INEQUALITY"), Columns("INCLUDE"));
    }

    private static string? ObjectName(XElement? element)
    {
        if (element?.Attribute("Table") is null)
        {
            return null;
        }

        var table = $"{Unquote(element.Attribute("Schema")?.Value)}.{Unquote(element.Attribute("Table")?.Value)}";
        return element.Attribute("Index") is { } index ? $"{table} ({Unquote(index.Value)})" : table;
    }

    private static string Unquote(string? name) => name?.Trim('[', ']') ?? string.Empty;

    private static double Number(XAttribute? attribute) =>
        attribute is not null && double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
}
