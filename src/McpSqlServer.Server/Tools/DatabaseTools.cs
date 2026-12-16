using System.ComponentModel;
using System.Text.Json;
using McpSqlServer.Audit;
using McpSqlServer.Execution;
using McpSqlServer.Schema;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpSqlServer.Tools;

/// <summary>The tools an MCP client can call. Each one only reads.</summary>
[McpServerToolType]
internal sealed class DatabaseTools(SchemaReader schemaReader, QueryService queryService)
{
    [McpServerTool(Name = "list_schemas", Title = "List schemas", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the database schemas this server may read, with the number of tables and views in each.")]
    public Task<SchemaList> ListSchemasAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken) =>
        schemaReader.ListSchemasAsync(AuditFilter.Scope(context), cancellationToken);

    [McpServerTool(Name = "list_tables", Title = "List tables", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists tables and views in the allowed schemas, one page at a time. Pass nextOffset as offset to get the next page.")]
    public Task<TableList> ListTablesAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("Only list this schema. Leave empty for all allowed schemas.")] string? schema = null,
        [Description("Number of tables to skip. Default 0.")] int offset = 0,
        [Description("Tables on one page. The server has a maximum.")] int? pageSize = null,
        CancellationToken cancellationToken = default) =>
        schemaReader.ListTablesAsync(AuditFilter.Scope(context), schema, offset, pageSize, cancellationToken);

    [McpServerTool(Name = "describe_table", Title = "Describe a table", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the columns, primary key, indexes and foreign keys of one table or view. Masked columns are marked.")]
    public Task<TableDescription> DescribeTableAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("Schema name, for example rental.")] string? schema = null,
        [Description("Table or view name.")] string? table = null,
        CancellationToken cancellationToken = default) =>
        schemaReader.DescribeTableAsync(AuditFilter.Scope(context), schema, table, cancellationToken);

    [McpServerTool(Name = "run_query", Title = "Run a read-only query", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description(
        "Runs one T-SQL SELECT statement and returns one page of rows. Only a single SELECT is accepted. " +
        "Write tables as schema.table. Put values in parameters (@name in the SQL) and not in the SQL text. " +
        "Add ORDER BY to get stable pages. Each row is an array of values in column order.")]
    public Task<QueryResult> RunQueryAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("One SELECT statement.")] string? sql = null,
        [Description("Values for the @name parameters in the SQL: strings, numbers, booleans or null.")] Dictionary<string, JsonElement>? parameters = null,
        [Description("Number of rows to skip. Default 0.")] int offset = 0,
        [Description("Rows on one page. The server has a maximum.")] int? pageSize = null,
        CancellationToken cancellationToken = default) =>
        queryService.RunAsync(AuditFilter.Scope(context), sql, parameters, offset, pageSize, cancellationToken);

    [McpServerTool(Name = "explain_query", Title = "Explain a query plan", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description(
        "Returns the estimated execution plan of one SELECT statement without running it: " +
        "operators with estimated rows and cost, missing index suggestions and plan warnings.")]
    public Task<QueryPlan> ExplainQueryAsync(
        RequestContext<CallToolRequestParams> context,
        [Description("One SELECT statement.")] string? sql = null,
        [Description("Values for the @name parameters in the SQL.")] Dictionary<string, JsonElement>? parameters = null,
        CancellationToken cancellationToken = default) =>
        queryService.ExplainAsync(AuditFilter.Scope(context), sql, parameters, cancellationToken);
}
