namespace McpSqlServer.UnitTests;

public sealed class StatementValidatorAllowedTests
{
    public static TheoryData<string> AllowedStatements =>
    [
        "SELECT 1",
        "SELECT 1;",
        "  select 1  ",
        "select * from rental.Stations",
        "SELECT TOP (10) StationId, Name FROM rental.Stations ORDER BY Name",
        "SELECT StationId FROM rental.Stations ORDER BY 1",
        "SELECT [Name] FROM [rental].[Stations]",
        "SELECT \"Name\" FROM \"rental\".\"Stations\"",
        "SELECT Name FROM RENTAL.STATIONS",
        "SELECT Name FROM rental.Stations WITH (NOLOCK)",
        "SELECT Name FROM rental.Stations WITH (READPAST)",
        "SELECT s.Name, COUNT(*) AS Rentals FROM rental.Rentals r JOIN rental.Stations s ON s.StationId = r.StartStationId GROUP BY s.Name HAVING COUNT(*) > 10",
        "SELECT * FROM rental.Rentals WHERE StartedAt >= @from AND StartedAt < @to ORDER BY StartedAt OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY",
        "WITH busy AS (SELECT StartStationId, COUNT(*) AS n FROM rental.Rentals GROUP BY StartStationId) SELECT * FROM busy WHERE n > @min",
        "WITH a AS (SELECT 1 AS x), b AS (SELECT x FROM a) SELECT * FROM b",
        "WITH r AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM r WHERE n < 5) SELECT n FROM r",
        "SELECT /* a comment */ 1 -- and a trailing one",
        "SELECT 1 /* outer /* nested */ still a comment */",
        "SELECT 'DROP TABLE rental.Stations' AS Text",
        "SELECT '; DELETE FROM rental.Rentals --' AS Text",
        "SELECT 'GO' AS Text",
        "SELECT N'/* not a comment */ EXEC xp_cmdshell' AS Text",
        "SELECT Name FROM rental.Stations UNION ALL SELECT Model FROM rental.Bikes",
        "SELECT Name FROM rental.Stations EXCEPT SELECT Model FROM rental.Bikes",
        "SELECT * FROM (SELECT StationId, Name FROM rental.Stations) AS s",
        "SELECT * FROM (VALUES (1, 'a'), (2, 'b')) AS v (Id, Name)",
        "SELECT value FROM STRING_SPLIT(@list, ',')",
        "SELECT * FROM OPENJSON(@json)",
        "SELECT r.RentalId FROM rental.Rentals r WHERE EXISTS (SELECT 1 FROM rental.Bikes b WHERE b.BikeId = r.BikeId)",
        "SELECT * FROM rental.Stations s CROSS APPLY (SELECT TOP 1 * FROM rental.Bikes b WHERE b.HomeStationId = s.StationId) x",
        "SELECT Name, ROW_NUMBER() OVER (ORDER BY Capacity DESC) AS Position FROM rental.Stations",
        "SELECT District, [24], [18] FROM (SELECT District, Capacity, StationId FROM rental.Stations) s PIVOT (COUNT(StationId) FOR Capacity IN ([24], [18])) p",
        "SELECT CAST(GETDATE() AS date), CURRENT_TIMESTAMP, TRY_CONVERT(int, '5'), COALESCE(NULL, 1), NULLIF(1, 2), LEFT('abc', 1)",
        "SELECT UPPER(Name), LEN(Name), DATEDIFF(DAY, OpenedOn, GETDATE()), ROUND(Capacity / 3.0, 1) FROM rental.Stations",
        "SELECT District, STRING_AGG(Name, ', ') AS Names, MAX(Capacity) FROM rental.Stations GROUP BY District",
        "SELECT DISTINCT District FROM rental.Stations",
        "SELECT DISTINCT City FROM crm.Customers",
        "SELECT StationId FROM rental.Stations ORDER BY (1)",
        "SELECT Name COLLATE Latin1_General_BIN FROM rental.Stations",
        "SELECT j.[key], j.value FROM OPENJSON(@json) WITH ([key] nvarchar(50), value int) AS j",
        "SELECT IIF(Retired = 1, 'yes', 'no') FROM rental.Bikes OPTION (RECOMPILE)",
        "WITH r AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM r WHERE n < 500) SELECT n FROM r OPTION (MAXRECURSION 500)",
        "SELECT CHECKSUM(*) FROM rental.Stations",
        "SELECT CustomerId, FullName, City FROM crm.Customers WHERE City = @city",
        "SELECT COUNT(*) FROM crm.Customers",
        "SELECT Email FROM crm.Customers",
        "SELECT * FROM crm.Customers",
        "SELECT c.* FROM crm.Customers c JOIN rental.Rentals r ON r.CustomerId = c.CustomerId",
        "SELECT c.FullName FROM crm.Customers c WHERE EXISTS (SELECT 1 FROM rental.Rentals r WHERE r.CustomerId = c.CustomerId)",
    ];

    [Theory]
    [MemberData(nameof(AllowedStatements))]
    public void A_single_read_only_select_is_accepted(string sql)
    {
        var result = TestPolicy.Validator().Validate(sql);

        Assert.True(result.IsValid, $"{result.Reason}: {result.Message}");
        Assert.Equal(sql, result.Statement!.Sql);
    }

    [Theory]
    [InlineData("SELECT * FROM crm.Customers", "Email,Phone")]
    [InlineData("(SELECT * FROM crm.Customers)", "Email,Phone")]
    [InlineData("SELECT c.* FROM crm.Customers AS c", "Email,Phone")]
    [InlineData("SELECT r.*, c.FullName FROM rental.Rentals r JOIN crm.Customers c ON c.CustomerId = r.CustomerId", "Email,Phone")]
    [InlineData("SELECT CustomerId, Email FROM crm.Customers", "Email")]
    [InlineData("SELECT c.Phone, c.FullName FROM crm.Customers AS c", "Phone")]
    [InlineData("SELECT [EMAIL] FROM crm.Customers", "EMAIL")]
    [InlineData("SELECT CustomerId FROM crm.Customers", "")]
    [InlineData("SELECT StationId FROM rental.Stations", "")]
    public void Masked_columns_are_reported_for_the_result(string sql, string expected)
    {
        var result = TestPolicy.Validator().Validate(sql);

        Assert.True(result.IsValid, $"{result.Reason}: {result.Message}");
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), result.Statement!.MaskedColumns.Order());
    }

    [Fact]
    public void A_masked_name_in_another_table_is_not_masked()
    {
        var result = TestPolicy.Validator().Validate("SELECT Email FROM rental.Stations WHERE Email LIKE 'a%'");

        Assert.True(result.IsValid, $"{result.Reason}: {result.Message}");
        Assert.Empty(result.Statement!.MaskedColumns);
    }
}
