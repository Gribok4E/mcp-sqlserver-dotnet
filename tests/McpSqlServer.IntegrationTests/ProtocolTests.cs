using System.Text.Json;

namespace McpSqlServer.IntegrationTests;

public sealed class ProtocolTests(SqlServerFixture sql)
{
    [Fact]
    public async Task The_server_offers_five_read_only_tools_with_output_schemas()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);
        await using var client = await app.ConnectAsync();

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            ["describe_table", "explain_query", "list_schemas", "list_tables", "run_query"],
            tools.Select(tool => tool.Name).Order());
        Assert.All(tools, tool =>
        {
            Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint);
            Assert.NotNull(tool.ProtocolTool.OutputSchema);
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
        });
        Assert.Equal("mcp-sqlserver-dotnet", client.ServerInfo?.Name);
    }

    [Fact]
    public async Task List_schemas_returns_only_the_allowed_schemas()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("list_schemas");

        Assert.False(reply.IsError, reply.Text);
        var schemas = reply.Data.GetProperty("schemas").EnumerateArray().ToList();
        Assert.Equal(["crm", "rental"], schemas.Select(schema => schema.GetProperty("name").GetString()));
        var rental = schemas[1];
        Assert.Equal(3, rental.GetProperty("tables").GetInt32());
        Assert.Equal(1, rental.GetProperty("views").GetInt32());
    }

    [Fact]
    public async Task List_tables_pages_through_tables_and_views()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var first = await app.CallAsync("list_tables", new { pageSize = 2 });
        var second = await app.CallAsync("list_tables", new { pageSize = 2, offset = first.Data.GetProperty("nextOffset").GetInt32() });
        var third = await app.CallAsync("list_tables", new { pageSize = 2, offset = second.Data.GetProperty("nextOffset").GetInt32() });

        Assert.Equal(["crm.Customers", "rental.Bikes"], Names(first));
        Assert.Equal(["rental.Rentals", "rental.Stations"], Names(second));
        Assert.Equal(["rental.StationUsage"], Names(third));
        Assert.Equal(JsonValueKind.Null, third.Data.GetProperty("nextOffset").ValueKind);

        var rentals = second.Data.GetProperty("tables")[0];
        Assert.Equal("table", rentals.GetProperty("kind").GetString());
        Assert.Equal(5000, rentals.GetProperty("approximateRows").GetInt64());
        var view = third.Data.GetProperty("tables")[0];
        Assert.Equal("view", view.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, view.GetProperty("approximateRows").ValueKind);
    }

    [Fact]
    public async Task List_tables_can_be_limited_to_one_schema()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("list_tables", new { schema = "crm" });

        Assert.Equal(["crm.Customers"], Names(reply));
    }

    [Fact]
    public async Task An_empty_schema_argument_means_all_allowed_schemas()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("list_tables", new { schema = "" });

        Assert.Contains("crm.Customers", Names(reply));
        Assert.Contains("rental.Stations", Names(reply));
    }

    [Theory]
    [InlineData("hr")]
    [InlineData("sys")]
    [InlineData("dbo")]
    public async Task List_tables_refuses_a_schema_outside_the_list(string schema)
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("list_tables", new { schema });

        Assert.True(reply.IsError);
        Assert.Equal("schema_not_allowed", reply.Reason);
    }

    [Fact]
    public async Task Describe_table_returns_columns_keys_and_indexes_and_marks_masked_columns()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("describe_table", new { schema = "crm", table = "customers" });

        Assert.False(reply.IsError, reply.Text);
        Assert.Equal("Customers", reply.Data.GetProperty("name").GetString());
        Assert.Equal("table", reply.Data.GetProperty("kind").GetString());

        var columns = reply.Data.GetProperty("columns").EnumerateArray().ToDictionary(column => column.GetProperty("name").GetString()!);
        Assert.Equal(["CustomerId", "FullName", "Email", "Phone", "City", "Membership", "JoinedOn"], columns.Keys);
        Assert.Equal("int", columns["CustomerId"].GetProperty("type").GetString());
        Assert.True(columns["CustomerId"].GetProperty("primaryKey").GetBoolean());
        Assert.True(columns["CustomerId"].GetProperty("identity").GetBoolean());
        Assert.Equal("nvarchar(200)", columns["Email"].GetProperty("type").GetString());
        Assert.True(columns["Email"].GetProperty("masked").GetBoolean());
        Assert.True(columns["Phone"].GetProperty("masked").GetBoolean());
        Assert.True(columns["Phone"].GetProperty("nullable").GetBoolean());
        Assert.False(columns["FullName"].GetProperty("masked").GetBoolean());
        Assert.Equal("date", columns["JoinedOn"].GetProperty("type").GetString());

        var indexes = reply.Data.GetProperty("indexes").EnumerateArray().ToDictionary(index => index.GetProperty("name").GetString()!);
        Assert.True(indexes["PK_Customers"].GetProperty("primaryKey").GetBoolean());
        Assert.Equal("clustered", indexes["PK_Customers"].GetProperty("kind").GetString());
        Assert.Equal(["City"], Strings(indexes["IX_Customers_City"].GetProperty("columns")));
        Assert.Equal(["Membership"], Strings(indexes["IX_Customers_City"].GetProperty("includedColumns")));
    }

    [Fact]
    public async Task Describe_table_lists_foreign_keys_but_hides_the_ones_into_other_schemas()
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("describe_table", new { schema = "rental", table = "Rentals" });

        var keys = reply.Data.GetProperty("foreignKeys").EnumerateArray().ToDictionary(key => key.GetProperty("name").GetString()!);
        Assert.Equal(["FK_Rentals_Bikes", "FK_Rentals_Customers", "FK_Rentals_EndStation", "FK_Rentals_StartStation"], keys.Keys.Order());
        Assert.Equal("crm.Customers", keys["FK_Rentals_Customers"].GetProperty("referencedTable").GetString());
        Assert.Equal(["CustomerId"], Strings(keys["FK_Rentals_Customers"].GetProperty("columns")));
        Assert.Equal(["CustomerId"], Strings(keys["FK_Rentals_Customers"].GetProperty("referencedColumns")));
        Assert.DoesNotContain("hr.", reply.Text);
    }

    [Fact]
    public async Task Describe_table_works_for_a_view()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("describe_table", new { schema = "rental", table = "StationUsage" });

        Assert.Equal("view", reply.Data.GetProperty("kind").GetString());
        Assert.Equal(6, reply.Data.GetProperty("columns").GetArrayLength());
        Assert.Equal(0, reply.Data.GetProperty("indexes").GetArrayLength());
    }

    [Theory]
    [InlineData("rental", "Nothing", "table_not_found")]
    [InlineData("rental", "Stations'; DROP TABLE rental.Stations; --", "table_not_found")]
    [InlineData("hr", "Staff", "schema_not_allowed")]
    [InlineData("sys", "objects", "schema_not_allowed")]
    [InlineData("", "Stations", "invalid_argument")]
    public async Task Describe_table_refuses_what_it_may_not_show(string schema, string table, string reason)
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("describe_table", new { schema, table });

        Assert.True(reply.IsError);
        Assert.Equal(reason, reply.Reason);
        Assert.Equal(12, await sql.ScalarAsync<int>("SELECT COUNT(*) FROM rental.Stations"));
    }

    private static List<string> Names(ToolReply reply) => reply.Data.GetProperty("tables").EnumerateArray()
        .Select(table => $"{table.GetProperty("schema").GetString()}.{table.GetProperty("name").GetString()}")
        .ToList();

    private static List<string?> Strings(JsonElement array) => array.EnumerateArray().Select(item => item.GetString()).ToList();
}
