using McpSqlServer.Audit;

namespace McpSqlServer.IntegrationTests;

public sealed class AuditTests(SqlServerFixture sql)
{
    [Fact]
    public async Task A_query_writes_one_record_with_the_statement_but_without_values()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new
        {
            sql = "SELECT Name, District /* why */ FROM rental.Stations\n WHERE District = 'Harbor' OR Name = @name",
            parameters = new { name = "Mill Park" },
        });

        Assert.Contains("Lighthouse Pier", reply.Text);
        var record = Assert.Single(app.Audit.Records);
        Assert.Equal("run_query", record.Tool);
        Assert.Equal("SELECT Name, District FROM rental.Stations WHERE District = ? OR Name = @name", record.Statement);
        Assert.Equal(4, record.RowCount);
        Assert.Equal(AuditOutcome.Ok, record.Outcome);
        Assert.Null(record.Reason);
        Assert.True(record.DurationMs >= 0);
        Assert.DoesNotContain("Harbor", record.ToString());
        Assert.DoesNotContain("Mill Park", record.ToString());
        Assert.DoesNotContain("Lighthouse", record.ToString());
    }

    [Fact]
    public async Task A_refused_statement_is_recorded_with_its_reason()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        await app.CallAsync("run_query", new { sql = "UPDATE crm.Customers SET Email = 'x@example.com' WHERE CustomerId = 1" });

        var record = Assert.Single(app.Audit.Records);
        Assert.Equal(AuditOutcome.Rejected, record.Outcome);
        Assert.Equal("not_a_select", record.Reason);
        Assert.Equal("UPDATE crm.Customers SET Email = ? WHERE CustomerId = ?", record.Statement);
        Assert.Null(record.RowCount);
    }

    [Fact]
    public async Task A_database_error_is_recorded_as_an_error()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).WithoutValidator();

        await app.CallAsync("run_query", new { sql = "DELETE FROM rental.Rentals" });

        var record = Assert.Single(app.Audit.Records);
        Assert.Equal(AuditOutcome.Error, record.Outcome);
        Assert.Equal("permission_denied", record.Reason);
        Assert.Null(record.RowCount);
    }

    [Fact]
    public async Task Every_tool_writes_exactly_one_record_for_each_call()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        await app.CallAsync("list_schemas");
        await app.CallAsync("list_tables");
        await app.CallAsync("describe_table", new { schema = "rental", table = "Bikes" });
        await app.CallAsync("describe_table", new { schema = "hr", table = "Staff" });
        await app.CallAsync("run_query", new { sql = "SELECT TOP (3) BikeId FROM rental.Bikes" });
        await app.CallAsync("explain_query", new { sql = "SELECT BikeId FROM rental.Bikes" });

        Assert.Equal(
            [
                ("list_schemas", "ok", null, 2),
                ("list_tables", "ok", null, 5),
                ("describe_table", "ok", null, 6),
                ("describe_table", "rejected", "schema_not_allowed", null),
                ("run_query", "ok", null, 3),
                ("explain_query", "ok", null, 1),
            ],
            app.Audit.Records.Select(record => (record.Tool, record.Outcome, record.Reason, record.RowCount)));
        Assert.Null(app.Audit.Records[0].Statement);
        Assert.Equal("SELECT BikeId FROM rental.Bikes", app.Audit.Records[5].Statement);
    }

    [Fact]
    public async Task A_call_to_an_unknown_tool_is_refused()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var exception = await Record.ExceptionAsync(() => app.CallAsync("drop_everything", new { sql = "DROP TABLE rental.Rentals" }));

        Assert.NotNull(exception);
        var record = Assert.Single(app.Audit.Records);
        Assert.Equal(("drop_everything", "error", "tool_failed"), (record.Tool, record.Outcome, record.Reason));
        Assert.Null(record.Statement);
        Assert.Equal(5000, await sql.ScalarAsync<int>("SELECT COUNT(*) FROM rental.Rentals"));
    }

    [Theory]
    [InlineData("""{ "sql": "SELECT 1", "offset": "abc" }""")]
    [InlineData("""{ "sql": 5 }""")]
    [InlineData("""{ "sql": "SELECT 1", "parameters": "none" }""")]
    public async Task Arguments_of_the_wrong_type_get_a_reason_code_and_a_record(string arguments)
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(arguments));

        Assert.True(reply.IsError);
        Assert.Equal("tool_failed: The call failed. Check the names and types of the arguments.", reply.Text);
        var record = Assert.Single(app.Audit.Records);
        Assert.Equal(("error", "tool_failed"), (record.Outcome, record.Reason));
    }
}
