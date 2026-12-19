using System.Text.Json;

namespace McpSqlServer.IntegrationTests;

public sealed class RunQueryTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Rows_come_back_as_typed_arrays_in_column_order()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new
        {
            sql = """
                SELECT TOP (1) r.RentalId, s.Name, s.OpenedOn, r.StartedAt, r.Cost, b.IsElectric, r.HandledByStaffId,
                       CAST(1.1 AS real) AS Ratio, CAST(0x0AFF AS varbinary(4)) AS Bytes,
                       CAST('6F9619FF-8B86-D011-B42D-00C04FC964FF' AS uniqueidentifier) AS Id
                FROM rental.Rentals r
                JOIN rental.Stations s ON s.StationId = r.StartStationId
                JOIN rental.Bikes b ON b.BikeId = r.BikeId
                WHERE r.RentalId = 1
                """,
        });

        Assert.False(reply.IsError, reply.Text);
        var columns = reply.Data.GetProperty("columns").EnumerateArray().Select(column => (column.GetProperty("name").GetString(), column.GetProperty("type").GetString())).ToList();
        Assert.Equal(
            [("RentalId", "int"), ("Name", "nvarchar"), ("OpenedOn", "date"), ("StartedAt", "datetime2"), ("Cost", "decimal"), ("IsElectric", "bit"),
             ("HandledByStaffId", "int"), ("Ratio", "real"), ("Bytes", "varbinary"), ("Id", "uniqueidentifier")],
            columns);

        var row = Assert.Single(reply.Data.GetProperty("rows").EnumerateArray().ToList());
        Assert.Equal(1, row[0].GetInt32());
        Assert.Equal("Boathouse Row", row[1].GetString());
        Assert.Equal("2022-03-10", row[2].GetString());
        Assert.Equal("2025-01-01T07:37:00", row[3].GetString());
        Assert.Equal(3.40m, row[4].GetDecimal());
        Assert.Equal(JsonValueKind.True, row[5].ValueKind);
        Assert.Equal(JsonValueKind.Null, row[6].ValueKind);
        Assert.Equal("1.1", row[7].GetRawText());
        Assert.Equal("0x0AFF", row[8].GetString());
        Assert.Equal("6f9619ff-8b86-d011-b42d-00c04fc964ff", row[9].GetString());
        Assert.Equal(1, reply.Data.GetProperty("rowCount").GetInt32());
    }

    [Fact]
    public async Task Values_are_passed_as_parameters()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new
        {
            sql = "SELECT Name FROM rental.Stations WHERE District = @district AND Capacity >= @capacity AND OpenedOn < @before ORDER BY Name",
            parameters = new { district = "Harbor", capacity = 20, before = "2021-06-01" },
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.Equal(["Lighthouse Pier"], Column(reply, 0));
    }

    [Fact]
    public async Task Sql_inside_a_parameter_value_is_only_a_value()
    {
        await using var app = new McpApp(sql.AdminConnectionString);

        var reply = await app.CallAsync("run_query", new
        {
            sql = "SELECT Name FROM rental.Stations WHERE Name = @name",
            parameters = new { name = "x'; DROP TABLE rental.Rentals; --" },
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.Equal(0, reply.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(5000, await sql.ScalarAsync<int>("SELECT COUNT(*) FROM rental.Rentals"));
    }

    [Fact]
    public async Task Pages_follow_next_offset_until_the_row_limit()
    {
        await using var app = new McpApp(sql.ReaderConnectionString)
            .With("Safety:MaxRows", "250")
            .With("Safety:MaxPageSize", "100");
        const string Query = "SELECT RentalId FROM rental.Rentals ORDER BY RentalId";

        var first = await app.CallAsync("run_query", new { sql = Query, pageSize = 100 });
        var second = await app.CallAsync("run_query", new { sql = Query, pageSize = 100, offset = 100 });
        var third = await app.CallAsync("run_query", new { sql = Query, pageSize = 100, offset = 200 });
        var beyond = await app.CallAsync("run_query", new { sql = Query, pageSize = 100, offset = 250 });

        Assert.Equal(100, first.Data.GetProperty("nextOffset").GetInt32());
        Assert.False(first.Data.GetProperty("rowLimitReached").GetBoolean());
        Assert.Equal(1, first.Data.GetProperty("rows")[0][0].GetInt32());
        Assert.Equal(200, second.Data.GetProperty("nextOffset").GetInt32());
        Assert.Equal(101, second.Data.GetProperty("rows")[0][0].GetInt32());

        Assert.Equal(50, third.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(250, third.Data.GetProperty("rows")[49][0].GetInt32());
        Assert.Equal(JsonValueKind.Null, third.Data.GetProperty("nextOffset").ValueKind);
        Assert.True(third.Data.GetProperty("rowLimitReached").GetBoolean());

        Assert.True(beyond.IsError);
        Assert.Equal("row_limit", beyond.Reason);
    }

    [Fact]
    public async Task The_default_page_size_is_used_and_a_larger_page_size_is_cut_to_the_maximum()
    {
        await using var app = new McpApp(sql.ReaderConnectionString)
            .With("Safety:DefaultPageSize", "7")
            .With("Safety:MaxPageSize", "20");
        const string Query = "SELECT RentalId FROM rental.Rentals ORDER BY RentalId";

        var byDefault = await app.CallAsync("run_query", new { sql = Query });
        var tooLarge = await app.CallAsync("run_query", new { sql = Query, pageSize = 100000 });

        Assert.Equal(7, byDefault.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(20, tooLarge.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(20, tooLarge.Data.GetProperty("nextOffset").GetInt32());
    }

    [Fact]
    public async Task The_last_page_has_no_next_offset()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var all = await app.CallAsync("run_query", new { sql = "SELECT StationId FROM rental.Stations ORDER BY StationId", pageSize = 12 });
        var after = await app.CallAsync("run_query", new { sql = "SELECT StationId FROM rental.Stations ORDER BY StationId", offset = 50 });

        Assert.Equal(12, all.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, all.Data.GetProperty("nextOffset").ValueKind);
        Assert.False(all.Data.GetProperty("rowLimitReached").GetBoolean());
        Assert.Equal(0, after.Data.GetProperty("rowCount").GetInt32());
        Assert.Equal(1, after.Data.GetProperty("columns").GetArrayLength());
    }

    [Fact]
    public async Task Money_and_smallmoney_are_returned_as_numbers()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = "SELECT CAST(12.3456 AS money) AS Price, CAST(1.5 AS smallmoney) AS Fee" });

        Assert.False(reply.IsError);
        var row = reply.Data.GetProperty("rows")[0];
        Assert.Equal(12.3456m, row[0].GetDecimal());
        Assert.Equal(1.5m, row[1].GetDecimal());
    }

    [Fact]
    public async Task A_decimal_with_38_digits_keeps_every_digit()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = "SELECT CAST(99999999999999999999999999999999999999 AS decimal(38,0)) AS Big, CAST(12.50 AS decimal(9,2)) AS Small" });

        var row = reply.Data.GetProperty("rows")[0];
        Assert.Equal(JsonValueKind.Number, row[0].ValueKind);
        Assert.Equal("99999999999999999999999999999999999999", row[0].GetRawText());
        Assert.Equal(12.50m, row[1].GetDecimal());
    }

    [Fact]
    public async Task A_very_large_value_is_cut_by_the_database_before_it_is_sent()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        var reply = await app.CallAsync("run_query", new { sql = "SELECT REPLICATE(CAST('x' AS varchar(max)), 50000000) AS Huge, REPLICATE(CAST(N'y' AS nvarchar(max)), 5000) AS Wide" });

        var row = reply.Data.GetProperty("rows")[0];
        Assert.Equal(new string('x', 1000) + "...", row[0].GetString());
        Assert.Equal(new string('y', 1000) + "...", row[1].GetString());
        Assert.Equal(2, reply.Data.GetProperty("truncatedCells").GetInt32());
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Long_text_is_cut_and_counted()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).With("Safety:MaxCellCharacters", "16");

        var reply = await app.CallAsync("run_query", new { sql = "SELECT REPLICATE('x', 100) AS Long, 'short' AS Short" });

        var row = reply.Data.GetProperty("rows")[0];
        Assert.Equal(new string('x', 16) + "...", row[0].GetString());
        Assert.Equal("short", row[1].GetString());
        Assert.Equal(1, reply.Data.GetProperty("truncatedCells").GetInt32());
    }

    [Fact]
    public async Task A_query_that_runs_too_long_is_stopped()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).With("Safety:CommandTimeoutSeconds", "1");

        var reply = await app.CallAsync("run_query", new
        {
            sql = "SELECT COUNT_BIG(*) FROM rental.Rentals a CROSS JOIN rental.Rentals b CROSS JOIN rental.Rentals c WHERE a.Cost + b.Cost > c.Cost",
        });

        Assert.True(reply.IsError);
        Assert.Equal("timeout: The query ran longer than 1 seconds and was stopped.", reply.Text);
    }

    [Fact]
    public async Task The_deadline_also_covers_the_time_spent_reading_rows()
    {
        await using var app = new McpApp(sql.ReaderConnectionString).With("Safety:CommandTimeoutSeconds", "2");
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var reply = await app.CallAsync("run_query", new { sql = "SELECT REPLICATE(CAST('x' AS varchar(max)), 2000000000) AS Big FROM rental.Rentals" });

        Assert.True(reply.IsError);
        Assert.Equal("timeout", reply.Reason);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"It took {watch.Elapsed}.");
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 0)]
    [InlineData(0, -5)]
    public async Task Bad_paging_arguments_are_refused(int offset, int pageSize)
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = "SELECT 1", offset, pageSize });

        Assert.True(reply.IsError);
        Assert.Equal("invalid_argument", reply.Reason);
    }

    [Fact]
    public async Task A_bad_parameter_is_refused()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = "SELECT @ids", parameters = new { ids = new[] { 1, 2 } } });

        Assert.True(reply.IsError);
        Assert.Equal("invalid_parameter", reply.Reason);
    }

    [Fact]
    public async Task A_missing_parameter_or_column_is_explained()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var missingParameter = await app.CallAsync("run_query", new { sql = "SELECT Name FROM rental.Stations WHERE StationId = @id" });
        var missingColumn = await app.CallAsync("run_query", new { sql = "SELECT Colour FROM rental.Bikes" });

        Assert.Equal("sql_error: Must declare the scalar variable \"@id\".", missingParameter.Text);
        Assert.Equal("sql_error: Invalid column name 'Colour'.", missingColumn.Text);
    }

    [Fact]
    public async Task A_database_error_that_could_print_data_gets_a_fixed_text()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new { sql = "SELECT CAST(Name AS int) FROM rental.Stations" });

        Assert.True(reply.IsError);
        Assert.Equal("sql_error: SQL Server returned error 245.", reply.Text);
    }

    [Fact]
    public async Task A_missing_sql_argument_is_refused()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);

        var reply = await app.CallAsync("run_query", new { pageSize = 5 });

        Assert.True(reply.IsError);
        Assert.Equal("empty_statement", reply.Reason);
        Assert.Equal("rejected", Assert.Single(app.Audit.Records).Outcome);
    }

    private static List<string?> Column(ToolReply reply, int index) =>
        reply.Data.GetProperty("rows").EnumerateArray().Select(row => row[index].GetString()).ToList();
}
