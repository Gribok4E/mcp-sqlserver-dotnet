namespace McpSqlServer.IntegrationTests;

public sealed class ExplainQueryTests(SqlServerFixture sql)
{
    [Fact]
    public async Task The_plan_lists_operators_with_the_objects_they_read()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("explain_query", new
        {
            sql = "SELECT s.Name, COUNT(*) AS Rentals FROM rental.Rentals r JOIN rental.Stations s ON s.StationId = r.StartStationId GROUP BY s.Name",
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.True(reply.Data.GetProperty("estimatedCost").GetDouble() > 0);
        Assert.True(reply.Data.GetProperty("estimatedRows").GetDouble() > 0);

        var operators = reply.Data.GetProperty("operators").EnumerateArray().ToList();
        Assert.True(operators.Count >= 3);
        Assert.Equal(0, operators[0].GetProperty("depth").GetInt32());
        var objects = operators.Select(item => item.GetProperty("object").GetString()).Where(name => name is not null).ToList();
        Assert.Contains(objects, name => name!.StartsWith("rental.Rentals", StringComparison.Ordinal));
        Assert.Contains(objects, name => name!.StartsWith("rental.Stations", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_plan_works_with_parameters()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("explain_query", new
        {
            sql = "SELECT RentalId, Cost FROM rental.Rentals WHERE CustomerId = @customer",
            parameters = new { customer = 42 },
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.NotEmpty(reply.Data.GetProperty("operators").EnumerateArray());
    }

    [Fact]
    public async Task The_statement_is_not_run()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).With("Safety:CommandTimeoutSeconds", "5");

        var reply = await app.CallAsync("explain_query", new
        {
            sql = "SELECT COUNT_BIG(*) FROM rental.Rentals a CROSS JOIN rental.Rentals b CROSS JOIN rental.Rentals c WHERE a.Cost + b.Cost > c.Cost",
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.True(reply.Data.GetProperty("estimatedRows").GetDouble() >= 1);
    }

    [Fact]
    public async Task The_connection_runs_queries_again_after_a_plan()
    {
        await using var app = new McpApp(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(sql.ReaderConnectionString) { MaxPoolSize = 1, ApplicationName = "one-connection" }.ConnectionString);

        var plan = await app.CallAsync("explain_query", new { sql = "SELECT Name FROM rental.Stations" });
        var failedPlan = await app.CallAsync("explain_query", new { sql = "SELECT Missing FROM rental.Stations" });
        var rows = await app.CallAsync("run_query", new { sql = "SELECT Name FROM rental.Stations" });

        Assert.False(plan.IsError, plan.Text);
        Assert.Equal("sql_error: Invalid column name 'Missing'.", failedPlan.Text);
        Assert.False(rows.IsError, rows.Text);
        Assert.Equal(12, rows.Data.GetProperty("rowCount").GetInt32());
    }

    [Theory]
    [InlineData("DELETE FROM rental.Rentals", "not_a_select")]
    [InlineData("SELECT * FROM hr.Staff", "schema_not_allowed")]
    [InlineData("SELECT FullName FROM crm.Customers WHERE Email LIKE 'a%'", "denied_column")]
    [InlineData("SELECT 1; DROP TABLE rental.Stations", "multiple_statements")]
    public async Task The_same_rules_as_for_a_query_apply(string statement, string reason)
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("explain_query", new { sql = statement });

        Assert.True(reply.IsError);
        Assert.Equal(reason, reply.Reason);
    }
}
