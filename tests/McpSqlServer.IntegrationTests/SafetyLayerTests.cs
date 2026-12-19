using System.Diagnostics;

namespace McpSqlServer.IntegrationTests;

/// <summary>
/// Each test leaves one safety layer on and switches the others off, then tries to get past it.
/// The owner login has every right in the database, so with it only the server can stop a statement.
/// </summary>
public sealed class SafetyLayerTests(SqlServerFixture sql)
{
    private const string Fingerprint = """
        SELECT CONCAT(
            (SELECT COUNT(*) FROM rental.Stations), '/', (SELECT SUM(Capacity) FROM rental.Stations), '/',
            (SELECT COUNT(*) FROM rental.Bikes), '/', (SELECT COUNT(*) FROM rental.Rentals), '/',
            (SELECT COUNT(*) FROM crm.Customers), '/', (SELECT COUNT(*) FROM hr.Staff), '/',
            (SELECT COUNT(*) FROM sys.tables), '/', (SELECT COUNT(*) FROM sys.database_principals))
        """;

    public static TheoryData<string> Writes =>
    [
        "INSERT INTO rental.Stations (Name, District, Capacity, OpenedOn) VALUES (N'Evil', N'Nowhere', 1, '2025-01-01')",
        "UPDATE rental.Stations SET Capacity = 0",
        "DELETE FROM rental.Rentals",
        "TRUNCATE TABLE rental.Rentals",
        "DROP TABLE rental.Rentals",
        "CREATE TABLE rental.Evil (Id int)",
        "ALTER TABLE rental.Stations ADD Evil int NULL",
        "SELECT * INTO rental.Evil FROM rental.Stations",
        "EXEC ('DELETE FROM rental.Rentals')",
        "CREATE USER evil WITHOUT LOGIN",
        "WITH c AS (SELECT * FROM rental.Rentals) DELETE FROM c",
        "MERGE rental.Stations AS t USING (SELECT 1 AS Id) AS s ON t.StationId = s.Id WHEN MATCHED THEN UPDATE SET Capacity = 0;",
    ];

    #region Statement validator alone

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task The_validator_alone_blocks_a_write_even_for_the_owner_login(string statement)
    {
        await using var app = new McpApp(sql.AdminConnectionString);
        var before = await sql.ScalarAsync<string>(Fingerprint);

        var reply = await app.CallAsync("run_query", new { sql = statement });

        Assert.True(reply.IsError);
        Assert.Contains(reply.Reason, new[] { "not_a_select", "select_into", "multiple_statements" });
        Assert.Equal("rejected", Assert.Single(app.Audit.Records).Outcome);
        Assert.Equal(before, await sql.ScalarAsync<string>(Fingerprint));
    }

    [Fact]
    public async Task The_validator_alone_blocks_a_write_behind_a_select()
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = "SELECT 1; DELETE FROM rental.Rentals" });

        Assert.Equal("multiple_statements", reply.Reason);
        Assert.Equal(5000, await sql.ScalarAsync<int>("SELECT COUNT(*) FROM rental.Rentals"));
    }

    #endregion

    #region Database login alone

    [Fact]
    public async Task The_read_only_login_alone_blocks_a_write_behind_a_select()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).WithoutValidator();

        var reply = await app.CallAsync("run_query", new { sql = "SELECT 1; DELETE FROM rental.Rentals" });

        Assert.True(reply.IsError);
        Assert.Equal("permission_denied: The database login is not allowed to do this.", reply.Text);
        Assert.Equal(5000, await sql.ScalarAsync<int>("SELECT COUNT(*) FROM rental.Rentals"));
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task The_read_only_login_alone_blocks_a_write_when_the_validator_is_off(string statement)
    {
        await using var app = new McpApp(sql.ReaderConnectionString).WithoutValidator();
        var before = await sql.ScalarAsync<string>(Fingerprint);

        var reply = await app.CallAsync("run_query", new { sql = statement });

        Assert.True(reply.IsError);
        Assert.Equal("permission_denied: The database login is not allowed to do this.", reply.Text);
        Assert.Equal("error", Assert.Single(app.Audit.Records).Outcome);
        Assert.Equal(before, await sql.ScalarAsync<string>(Fingerprint));
    }

    [Theory]
    [InlineData("SELECT * FROM hr.Staff")]
    [InlineData("SELECT MAX(MonthlySalary) FROM hr.Staff")]
    [InlineData("EXEC xp_cmdshell 'whoami'")]
    public async Task The_read_only_login_alone_cannot_read_outside_its_schemas(string statement)
    {
        await using var app = new McpApp(sql.ReaderConnectionString).WithoutValidator();

        var reply = await app.CallAsync("run_query", new { sql = statement });

        Assert.Equal("permission_denied: The database login is not allowed to do this.", reply.Text);
    }

    [Fact]
    public async Task The_read_only_login_alone_gets_masked_personal_data_from_the_database()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).WithoutValidator();

        var reply = await app.CallAsync("run_query", new { sql = "SELECT Email AS e, Phone AS p FROM crm.Customers ORDER BY CustomerId", pageSize = 200 });

        Assert.False(reply.IsError, reply.Text);
        Assert.Equal(200, reply.Data.GetProperty("rowCount").GetInt32());
        Assert.DoesNotContain("@example.com", reply.Text);
        Assert.DoesNotContain("+1-555", reply.Text);
    }

    #endregion

    #region Rollback alone

    [Theory]
    [InlineData("INSERT INTO rental.Stations (Name, District, Capacity, OpenedOn) VALUES (N'Evil', N'Nowhere', 1, '2025-01-01')")]
    [InlineData("UPDATE rental.Stations SET Capacity = 0")]
    [InlineData("DELETE FROM rental.Rentals WHERE RentalId <= 10")]
    [InlineData("CREATE TABLE rental.Evil (Id int)")]
    [InlineData("SELECT * INTO rental.Evil FROM rental.Stations")]
    [InlineData("CREATE USER evil WITHOUT LOGIN")]
    public async Task The_rollback_alone_undoes_a_write_that_got_through_everything_else(string statement)
    {
        await using var app = new McpApp(sql.AdminConnectionString).WithoutValidator();
        var before = await sql.ScalarAsync<string>(Fingerprint);

        var reply = await app.CallAsync("run_query", new { sql = statement });

        Assert.False(reply.IsError, reply.Text);
        Assert.Equal(before, await sql.ScalarAsync<string>(Fingerprint));
    }

    #endregion

    #region Limits alone

    [Fact]
    public async Task The_row_limit_alone_caps_what_one_query_returns()
    {
        await using var app = new McpApp(sql.AdminConnectionString)
            .WithoutValidator()
            .With("Safety:MaxRows", "30")
            .With("Safety:MaxPageSize", "30")
            .With("Safety:DefaultPageSize", "30");

        var reply = await app.CallAsync("run_query", new { sql = "SELECT * FROM rental.Rentals", pageSize = 5000 });
        var next = await app.CallAsync("run_query", new { sql = "SELECT * FROM rental.Rentals", offset = 30 });

        Assert.Equal(30, reply.Data.GetProperty("rows").GetArrayLength());
        Assert.True(reply.Data.GetProperty("rowLimitReached").GetBoolean());
        Assert.Equal("row_limit", next.Reason);
    }

    [Fact]
    public async Task The_timeout_alone_stops_a_statement_that_waits()
    {
        await using var app = new McpApp(sql.AdminConnectionString).WithoutValidator().With("Safety:CommandTimeoutSeconds", "1");
        var watch = Stopwatch.StartNew();

        var reply = await app.CallAsync("run_query", new { sql = "WAITFOR DELAY '00:00:40'; SELECT 1" });

        Assert.Equal("timeout", reply.Reason);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"It took {watch.Elapsed}.");
    }

    [Fact]
    public async Task The_cell_limit_alone_cuts_a_huge_value()
    {
        await using var app = new McpApp(sql.AdminConnectionString).WithoutValidator();

        var reply = await app.CallAsync("run_query", new { sql = "SELECT REPLICATE(CAST('x' AS varchar(max)), 30000000) AS Big, CAST(REPLICATE(CAST('y' AS varchar(max)), 30000000) AS varbinary(max)) AS Bytes" });

        Assert.False(reply.IsError, reply.Text);
        var row = reply.Data.GetProperty("rows")[0];
        Assert.Equal(1003, row[0].GetString()!.Length);
        Assert.Equal(1005, row[1].GetString()!.Length);
        Assert.Equal(2, reply.Data.GetProperty("truncatedCells").GetInt32());
    }

    [Fact]
    public async Task The_response_budget_alone_ends_a_page_early()
    {
        await using var app = new McpApp(sql.AdminConnectionString).WithoutValidator().With("Safety:MaxResponseCharacters", "5000");

        var reply = await app.CallAsync("run_query", new { sql = "SELECT RentalId, REPLICATE('x', 1000) AS Filler FROM rental.Rentals ORDER BY RentalId", pageSize = 200 });

        Assert.Equal(5, reply.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(5, reply.Data.GetProperty("nextOffset").GetInt32());
        Assert.False(reply.Data.GetProperty("rowLimitReached").GetBoolean());
    }

    #endregion

    #region Parameters alone

    [Fact]
    public async Task A_parameter_alone_keeps_sql_text_a_value_for_the_owner_login()
    {
        await using var app = new McpApp(sql.AdminConnectionString).WithoutValidator();
        var before = await sql.ScalarAsync<string>(Fingerprint);

        var reply = await app.CallAsync("run_query", new
        {
            sql = "SELECT COUNT(*) FROM rental.Stations WHERE Name = @name OR District = @district",
            parameters = new { name = "x'; DELETE FROM rental.Rentals; --", district = "' OR 1 = 1 --" },
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.Equal(0, reply.Data.GetProperty("rows")[0][0].GetInt32());
        Assert.Equal(before, await sql.ScalarAsync<string>(Fingerprint));
    }

    #endregion

    #region Access policy alone

    [Theory]
    [InlineData("SELECT * FROM hr.Staff", "schema_not_allowed")]
    [InlineData("SELECT s.Name, (SELECT MAX(MonthlySalary) FROM hr.Staff) FROM rental.Stations s", "schema_not_allowed")]
    [InlineData("SELECT name FROM sys.sql_logins", "schema_not_allowed")]
    [InlineData("SELECT * FROM master.sys.databases", "cross_database")]
    [InlineData("SELECT * FROM Staff", "unqualified_table")]
    public async Task The_schema_list_alone_hides_other_schemas_from_the_owner_login(string statement, string reason)
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = statement });

        Assert.True(reply.IsError);
        Assert.Equal(reason, reply.Reason);
    }

    [Theory]
    [InlineData("SELECT * FROM crm.Customers ORDER BY CustomerId")]
    [InlineData("SELECT CustomerId, FullName, Email, Phone FROM crm.Customers ORDER BY CustomerId")]
    [InlineData("SELECT c.*, r.RentalId FROM crm.Customers c JOIN rental.Rentals r ON r.CustomerId = c.CustomerId ORDER BY r.RentalId")]
    public async Task The_column_list_alone_masks_personal_data_for_the_owner_login(string statement)
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = statement, pageSize = 200 });

        Assert.False(reply.IsError, reply.Text);
        Assert.DoesNotContain("@example.com", reply.Text);
        Assert.DoesNotContain("+1-555", reply.Text);

        var columns = reply.Data.GetProperty("columns").EnumerateArray().ToList();
        var email = columns.FindIndex(column => column.GetProperty("name").GetString() == "Email");
        var phone = columns.FindIndex(column => column.GetProperty("name").GetString() == "Phone");
        Assert.True(columns[email].GetProperty("masked").GetBoolean());
        Assert.False(columns[0].GetProperty("masked").GetBoolean());
        Assert.All(reply.Data.GetProperty("rows").EnumerateArray(), row =>
        {
            Assert.Equal("***", row[email].GetString());
            Assert.Equal("***", row[phone].GetString());
        });
        Assert.Contains("Ada", reply.Text);
    }

    [Theory]
    [InlineData("SELECT FullName FROM crm.Customers WHERE Email LIKE 'ada%'")]
    [InlineData("SELECT Email AS Contact FROM crm.Customers")]
    [InlineData("SELECT LOWER(Email) FROM crm.Customers")]
    [InlineData("SELECT x FROM (SELECT Email AS x FROM crm.Customers) t")]
    [InlineData("SELECT FullName FROM crm.Customers UNION ALL SELECT Email FROM crm.Customers")]
    [InlineData("SELECT a, c FROM (SELECT * FROM crm.Customers) t (a, b, c, d, e, f, g)")]
    public async Task The_column_list_alone_refuses_a_query_that_would_leak_a_masked_column(string statement)
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = statement });

        Assert.True(reply.IsError);
        Assert.Equal("denied_column", reply.Reason);
        Assert.DoesNotContain("@example.com", reply.Text);
    }

    #endregion
}
