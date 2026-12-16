using McpSqlServer.Validation;

namespace McpSqlServer.UnitTests;

public sealed class StatementValidatorRejectedTests
{
    public static TheoryData<string, RejectionReason> DataChanges => new()
    {
        { "INSERT INTO rental.Stations (Name) VALUES ('x')", RejectionReason.NotASelect },
        { "INSERT INTO rental.Stations (Name) SELECT Name FROM rental.Stations", RejectionReason.NotASelect },
        { "UPDATE rental.Stations SET Capacity = 0", RejectionReason.NotASelect },
        { "UPDATE s SET Capacity = 0 FROM rental.Stations s", RejectionReason.NotASelect },
        { "DELETE FROM rental.Rentals", RejectionReason.NotASelect },
        { "DELETE TOP (1) FROM rental.Rentals", RejectionReason.NotASelect },
        { "TRUNCATE TABLE rental.Rentals", RejectionReason.NotASelect },
        { "MERGE rental.Stations AS t USING rental.Stations AS s ON t.StationId = s.StationId WHEN MATCHED THEN UPDATE SET Capacity = 0;", RejectionReason.NotASelect },
        { "BULK INSERT rental.Stations FROM '/tmp/x.csv'", RejectionReason.NotASelect },
        { "SELECT * INTO rental.StationsCopy FROM rental.Stations", RejectionReason.SelectInto },
        { "SELECT * INTO #copy FROM rental.Stations", RejectionReason.SelectInto },
        { "SELECT Name INTO ##global FROM rental.Stations WHERE 1 = 0", RejectionReason.SelectInto },
        { "WITH c AS (SELECT * FROM rental.Rentals) DELETE FROM c", RejectionReason.NotASelect },
        { "WITH c AS (SELECT * FROM rental.Stations) UPDATE c SET Capacity = 0", RejectionReason.NotASelect },
        { "WITH c AS (SELECT 'x' AS Name) INSERT INTO rental.Stations (Name) SELECT Name FROM c", RejectionReason.NotASelect },
        { "WITH c AS (SELECT 1 AS Id) MERGE rental.Stations AS t USING c ON t.StationId = c.Id WHEN MATCHED THEN DELETE;", RejectionReason.NotASelect },
        { "INSERT INTO rental.Audit SELECT * FROM (DELETE FROM rental.Rentals OUTPUT deleted.*) AS d", RejectionReason.NotASelect },
        { "SELECT NEXT VALUE FOR rental.TicketNumbers", RejectionReason.SequenceAccess },
        { "SELECT @name = Name FROM rental.Stations", RejectionReason.VariableAssignment },
    };

    public static TheoryData<string, RejectionReason> SchemaChangesAndCommands => new()
    {
        { "DROP TABLE rental.Stations", RejectionReason.NotASelect },
        { "DROP DATABASE HarborBikes", RejectionReason.NotASelect },
        { "CREATE TABLE rental.Evil (Id int)", RejectionReason.NotASelect },
        { "CREATE TABLE #t (Id int)", RejectionReason.NotASelect },
        { "ALTER TABLE rental.Stations ADD Evil int", RejectionReason.NotASelect },
        { "CREATE INDEX IX_Evil ON rental.Stations (Name)", RejectionReason.NotASelect },
        { "CREATE OR ALTER PROCEDURE rental.Evil AS SELECT 1", RejectionReason.NotASelect },
        { "CREATE VIEW rental.Evil AS SELECT 1 AS x", RejectionReason.NotASelect },
        { "CREATE LOGIN evil WITH PASSWORD = 'x'", RejectionReason.NotASelect },
        { "ALTER ROLE db_owner ADD MEMBER mcp_reader", RejectionReason.NotASelect },
        { "GRANT CONTROL TO mcp_reader", RejectionReason.NotASelect },
        { "DENY SELECT ON rental.Stations TO public", RejectionReason.NotASelect },
        { "EXEC sp_who", RejectionReason.NotASelect },
        { "sp_who", RejectionReason.NotASelect },
        { "EXECUTE ('DROP TABLE rental.Stations')", RejectionReason.NotASelect },
        { "EXEC sp_executesql N'DELETE FROM rental.Rentals'", RejectionReason.NotASelect },
        { "EXEC xp_cmdshell 'whoami'", RejectionReason.NotASelect },
        { "EXEC ('SELECT 1') AT LinkedServer", RejectionReason.NotASelect },
        { "INSERT INTO rental.Stations (Name) EXEC sp_who", RejectionReason.NotASelect },
        { "USE master", RejectionReason.NotASelect },
        { "SET NOCOUNT ON", RejectionReason.NotASelect },
        { "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE", RejectionReason.NotASelect },
        { "DECLARE @x int = 1", RejectionReason.NotASelect },
        { "WAITFOR DELAY '00:00:30'", RejectionReason.NotASelect },
        { "BEGIN TRANSACTION", RejectionReason.NotASelect },
        { "COMMIT", RejectionReason.NotASelect },
        { "SHUTDOWN", RejectionReason.NotASelect },
        { "BACKUP DATABASE HarborBikes TO DISK = '/tmp/x.bak'", RejectionReason.NotASelect },
        { "DBCC CHECKDB", RejectionReason.NotASelect },
        { "KILL 55", RejectionReason.NotASelect },
        { "PRINT 'x'", RejectionReason.NotASelect },
        { "RECONFIGURE", RejectionReason.NotASelect },
        { "IF 1 = 1 SELECT 1", RejectionReason.NotASelect },
        { "BEGIN SELECT 1 END", RejectionReason.NotASelect },
        { "WHILE 1 = 1 SELECT 1", RejectionReason.NotASelect },
        { "BEGIN TRY SELECT 1 END TRY BEGIN CATCH SELECT 2 END CATCH", RejectionReason.NotASelect },
    };

    public static TheoryData<string, RejectionReason> StatementCountAndCommentTricks => new()
    {
        { "", RejectionReason.EmptyStatement },
        { "   \n\t ", RejectionReason.EmptyStatement },
        { "-- only a comment", RejectionReason.EmptyStatement },
        { "/* only a comment */", RejectionReason.EmptyStatement },
        { "SELECT 1; SELECT 2", RejectionReason.MultipleStatements },
        { "SELECT 1 SELECT 2", RejectionReason.MultipleStatements },
        { "SELECT 1; DROP TABLE rental.Stations", RejectionReason.MultipleStatements },
        { "SELECT 1 DROP TABLE rental.Stations", RejectionReason.MultipleStatements },
        { "SELECT 1;DELETE FROM rental.Rentals;--", RejectionReason.MultipleStatements },
        { "SELECT 1 -- harmless\nDELETE FROM rental.Rentals", RejectionReason.MultipleStatements },
        { "SELECT 1 /* a */ ; /* b */ DROP TABLE rental.Stations", RejectionReason.MultipleStatements },
        { "SELECT 1 /* outer /* nested */ end */; DROP TABLE rental.Stations", RejectionReason.MultipleStatements },
        { "SELECT 1 --*/ ; DROP TABLE rental.Stations\n; DROP TABLE rental.Bikes", RejectionReason.MultipleStatements },
        { "SELECT '--' ; DELETE FROM rental.Rentals", RejectionReason.MultipleStatements },
        { "SELECT 'it''s' ; DELETE FROM rental.Rentals --'", RejectionReason.MultipleStatements },
        { "/* SELECT 1 */ DELETE FROM rental.Rentals", RejectionReason.NotASelect },
        { "-- SELECT 1\nDROP TABLE rental.Stations", RejectionReason.NotASelect },
        { "/* comment */ EXEC /* comment */ sp_who", RejectionReason.NotASelect },
        { "SELECT 1 /* never closed", RejectionReason.ParseError },
        { "SELECT 'never closed", RejectionReason.ParseError },
        { "SE/**/LECT 1", RejectionReason.ParseError },
        { "SELECT FROM WHERE", RejectionReason.ParseError },
        { "SELECT 1\nGO\nDROP TABLE rental.Stations", RejectionReason.MultipleBatches },
        { "SELECT 1\nGO\nSELECT 2", RejectionReason.MultipleBatches },
        { "SELECT 1\ngo\nDELETE FROM rental.Rentals\ngo", RejectionReason.MultipleBatches },
        { "SELECT 1\nGO", RejectionReason.MultipleBatches },
        { "SELECT 1\nGO 5", RejectionReason.ParseError },
    };

    public static TheoryData<string, RejectionReason> SourcesOutsideThePolicy => new()
    {
        { "SELECT * FROM hr.Staff", RejectionReason.SchemaNotAllowed },
        { "SELECT * FROM [hr].[Staff]", RejectionReason.SchemaNotAllowed },
        { "SELECT * FROM dbo.Anything", RejectionReason.SchemaNotAllowed },
        { "SELECT * FROM sys.objects", RejectionReason.SchemaNotAllowed },
        { "SELECT * FROM sys.sql_logins", RejectionReason.SchemaNotAllowed },
        { "SELECT * FROM INFORMATION_SCHEMA.TABLES", RejectionReason.SchemaNotAllowed },
        { "SELECT s.Name FROM rental.Stations s JOIN hr.Staff h ON h.StaffId = s.StationId", RejectionReason.SchemaNotAllowed },
        { "SELECT 1 WHERE EXISTS (SELECT 1 FROM hr.Staff WHERE MonthlySalary > 5000)", RejectionReason.SchemaNotAllowed },
        { "SELECT (SELECT MAX(MonthlySalary) FROM hr.Staff) AS Top1", RejectionReason.SchemaNotAllowed },
        { "WITH s AS (SELECT * FROM hr.Staff) SELECT * FROM s", RejectionReason.SchemaNotAllowed },
        { "SELECT Name FROM rental.Stations UNION ALL SELECT FullName FROM hr.Staff", RejectionReason.SchemaNotAllowed },
        { "SELECT * FROM Stations", RejectionReason.UnqualifiedTable },
        { "SELECT * FROM #temp", RejectionReason.UnqualifiedTable },
        { "WITH a AS (SELECT * FROM b), b AS (SELECT 1 AS x) SELECT * FROM a", RejectionReason.UnqualifiedTable },
        { "SELECT * FROM @rows", RejectionReason.TableSourceNotAllowed },
        { "SELECT * FROM master.sys.databases", RejectionReason.CrossDatabase },
        { "SELECT * FROM master..sysdatabases", RejectionReason.CrossDatabase },
        { "SELECT * FROM OtherDb.rental.Stations", RejectionReason.CrossDatabase },
        { "SELECT * FROM LinkedServer.HarborBikes.rental.Stations", RejectionReason.LinkedServer },
        { "SELECT * FROM OPENQUERY(LinkedServer, 'SELECT 1')", RejectionReason.LinkedServer },
        { "SELECT * FROM OPENQUERY(LinkedServer, 'EXEC xp_cmdshell ''whoami''')", RejectionReason.LinkedServer },
        { "SELECT * FROM OPENROWSET('MSOLEDBSQL', 'Server=other;Trusted_Connection=yes;', 'SELECT 1') AS r", RejectionReason.Openrowset },
        { "SELECT * FROM OPENROWSET('MSOLEDBSQL', 'Server=.;Trusted_Connection=yes;', 'EXEC sp_who') AS r", RejectionReason.Openrowset },
        { "SELECT * FROM OPENROWSET(BULK '/etc/passwd', SINGLE_CLOB) AS f", RejectionReason.Openrowset },
        { "SELECT Name FROM rental.Stations WHERE StationId IN (SELECT 1 FROM OPENROWSET(BULK '/etc/passwd', SINGLE_CLOB) AS f)", RejectionReason.Openrowset },
        { "SELECT * FROM OPENDATASOURCE('MSOLEDBSQL', 'Data Source=other').HarborBikes.rental.Stations", RejectionReason.ExternalDataSource },
        { "SELECT * FROM OPENXML(@handle, '/root/row')", RejectionReason.TableSourceNotAllowed },
        { "SELECT * FROM CONTAINSTABLE(rental.Stations, Name, 'pier')", RejectionReason.TableSourceNotAllowed },
        { "SELECT * FROM ::fn_helpcollations()", RejectionReason.TableSourceNotAllowed },
        { "SELECT * FROM rental.SecretRows(1)", RejectionReason.UserFunction },
        { "SELECT * FROM sys.fn_my_permissions(NULL, 'DATABASE')", RejectionReason.UserFunction },
        { "SELECT rental.SecretValue(1)", RejectionReason.UserFunction },
        { "SELECT dbo.SecretValue(StationId) FROM rental.Stations", RejectionReason.UserFunction },
        { "SELECT * FROM rental.Stations WITH (TABLOCKX)", RejectionReason.TableHint },
        { "SELECT * FROM rental.Stations WITH (XLOCK, HOLDLOCK)", RejectionReason.TableHint },
        { "SELECT * FROM rental.Stations WITH (UPDLOCK)", RejectionReason.TableHint },
        { "SELECT * FROM rental.Stations FOR XML AUTO", RejectionReason.UnsupportedClause },
        { "SELECT * FROM rental.Stations FOR JSON PATH", RejectionReason.UnsupportedClause },
        { "SELECT * FROM crm.Customers FOR JSON AUTO", RejectionReason.UnsupportedClause },
        { "WITH XMLNAMESPACES ('urn:x' AS ns) SELECT 1", RejectionReason.UnsupportedClause },
    };

    public static TheoryData<string, RejectionReason> MaskedColumnLeaks => new()
    {
        { "SELECT FullName FROM crm.Customers WHERE Email LIKE 'a%'", RejectionReason.DeniedColumn },
        { "SELECT FullName FROM crm.Customers WHERE [email] = @value", RejectionReason.DeniedColumn },
        { "SELECT FullName FROM crm.Customers c WHERE c.Phone IS NULL", RejectionReason.DeniedColumn },
        { "SELECT UPPER(Email) FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT c.Email + '' FROM crm.Customers c", RejectionReason.DeniedColumn },
        { "SELECT \"EMAIL\" + N'' FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT SUBSTRING(Phone, 1, 3) FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT CASE WHEN Email LIKE 'a%' THEN 1 ELSE 0 END FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT Email AS Contact FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT Contact = Email FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT MIN(Email) FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT COUNT(DISTINCT Phone) FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT FullName FROM crm.Customers ORDER BY Phone", RejectionReason.DeniedColumn },
        { "SELECT TOP 1 Email FROM crm.Customers ORDER BY Email", RejectionReason.DeniedColumn },
        { "SELECT COUNT(*) FROM crm.Customers GROUP BY Email", RejectionReason.DeniedColumn },
        { "SELECT City FROM crm.Customers GROUP BY City HAVING MAX(Email) > 'm'", RejectionReason.DeniedColumn },
        { "SELECT c.FullName FROM crm.Customers c JOIN rental.Stations s ON s.Name = c.Email", RejectionReason.DeniedColumn },
        { "SELECT Leaked FROM (SELECT Email AS Leaked FROM crm.Customers) t", RejectionReason.DeniedColumn },
        { "SELECT (SELECT TOP 1 Email FROM crm.Customers) AS Leaked", RejectionReason.DeniedColumn },
        { "SELECT * FROM (SELECT * FROM crm.Customers) t", RejectionReason.DeniedColumn },
        { "SELECT a, c FROM (SELECT * FROM crm.Customers) t (a, b, c, d, e, f, g)", RejectionReason.DeniedColumn },
        { "WITH c AS (SELECT * FROM crm.Customers) SELECT * FROM c", RejectionReason.DeniedColumn },
        { "WITH c (a, b, c, d, e, f, g) AS (SELECT * FROM crm.Customers) SELECT c FROM c", RejectionReason.DeniedColumn },
        { "WITH c AS (SELECT Email AS Leaked FROM crm.Customers) SELECT Leaked FROM c", RejectionReason.DeniedColumn },
        { "SELECT Email FROM crm.Customers UNION ALL SELECT FullName FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT FullName FROM crm.Customers UNION ALL SELECT Email FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT * FROM crm.Customers UNION ALL SELECT * FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT Name FROM rental.Stations EXCEPT SELECT Phone FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT s.Name, x.* FROM rental.Stations s CROSS APPLY (SELECT TOP 1 * FROM crm.Customers) x", RejectionReason.DeniedColumn },
        { "SELECT FullName FROM crm.Customers WHERE EXISTS (SELECT * FROM rental.Rentals)", RejectionReason.DeniedColumn },
        { "SELECT CHECKSUM(*) FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT CustomerId, Leaked FROM crm.Customers UNPIVOT (Leaked FOR Source IN (Email, FullName)) u", RejectionReason.DeniedColumn },
        { "SELECT DISTINCT Phone FROM crm.Customers WHERE CustomerId IN (1, 101)", RejectionReason.DeniedColumn },
        { "SELECT DISTINCT * FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT TOP (2) Email COLLATE Latin1_General_BIN FROM crm.Customers", RejectionReason.DeniedColumn },
        { "SELECT TOP (3) Email, [1] FROM crm.Customers PIVOT (COUNT(FullName) FOR CustomerId IN ([1])) p", RejectionReason.DeniedColumn },
        { "SELECT TOP (4) Email, CustomerId FROM crm.Customers ORDER BY (1)", RejectionReason.OrderByPosition },
        { "SELECT CustomerId, Email FROM crm.Customers ORDER BY +2", RejectionReason.OrderByPosition },
        { "SELECT CustomerId, Email FROM crm.Customers ORDER BY - -2", RejectionReason.OrderByPosition },
        { "SELECT CustomerId, Email FROM crm.Customers ORDER BY +(-(+2)) DESC", RejectionReason.OrderByPosition },
        { "SELECT TOP 1 WITH TIES CustomerId, Phone FROM crm.Customers ORDER BY ((+2))", RejectionReason.OrderByPosition },
        { "SELECT * FROM crm.Customers ORDER BY ~3", RejectionReason.OrderByPosition },
        { "SELECT CustomerId FROM crm.Customers WHERE CONTAINS(*, 'bruno')", RejectionReason.FunctionNotAllowed },
        { "SELECT CustomerId FROM crm.Customers WHERE FREETEXT(*, 'bruno')", RejectionReason.FunctionNotAllowed },
        { "SELECT CustomerId FROM crm.Customers WHERE CONTAINS(FullName, 'bruno')", RejectionReason.FunctionNotAllowed },
        { "SELECT TOP (4) Email, CustomerId FROM crm.Customers ORDER BY ((1)) DESC", RejectionReason.OrderByPosition },
        { "SELECT * FROM crm.Customers ORDER BY 3", RejectionReason.OrderByPosition },
        { "SELECT TOP 5 * FROM crm.Customers ORDER BY 4 DESC", RejectionReason.OrderByPosition },
    };

    public static TheoryData<string, RejectionReason> NamesTheDatabaseReadsDifferently => new()
    {
        { "SELECT FullName FROM crm.Customers WHERE [Email ] LIKE 'a%'", RejectionReason.IdentifierNotAllowed },
        { "SELECT [Email ] AS e, [Phone ] AS p FROM crm.Customers", RejectionReason.IdentifierNotAllowed },
        { "SELECT FullName FROM crm.Customers WHERE \uFF25mail LIKE 'a%'", RejectionReason.IdentifierNotAllowed },
        { "SELECT FullName FROM crm.Customers WHERE [Em\u200Dail] LIKE 'a%'", RejectionReason.IdentifierNotAllowed },
        { "SELECT FullName FROM crm.[Customers ] WHERE Email LIKE 'a%'", RejectionReason.IdentifierNotAllowed },
        { "SELECT FullName FROM crm.\uFF23ustomers WHERE Email LIKE 'a%'", RejectionReason.IdentifierNotAllowed },
        { "SELECT COUNT(*) FROM crm.Customers WHERE \"Phone \" IS NULL", RejectionReason.IdentifierNotAllowed },
        { "SELECT CustomerId FROM crm.Customers ORDER BY ([Email ]) DESC", RejectionReason.IdentifierNotAllowed },
        { "SELECT * FROM [hr ].Staff", RejectionReason.SchemaNotAllowed },
        { "SELECT Name AS [Station name] FROM rental.Stations", RejectionReason.IdentifierNotAllowed },
        { "SELECT Name AS [x]]y] FROM rental.Stations", RejectionReason.IdentifierNotAllowed },
    };

    public static TheoryData<string, RejectionReason> FunctionsAndHints => new()
    {
        { "SELECT DB_NAME()", RejectionReason.FunctionNotAllowed },
        { "SELECT value, SCHEMA_NAME(value), USER_NAME(value), SUSER_NAME(value) FROM GENERATE_SERIES(1, 8)", RejectionReason.FunctionNotAllowed },
        { "SELECT OBJECT_ID('hr.Staff')", RejectionReason.FunctionNotAllowed },
        { "SELECT OBJECT_DEFINITION(OBJECT_ID('rental.StationUsage'))", RejectionReason.FunctionNotAllowed },
        { "SELECT COL_NAME(1, 1)", RejectionReason.FunctionNotAllowed },
        { "SELECT LOGINPROPERTY('sa', 'PasswordHash')", RejectionReason.FunctionNotAllowed },
        { "SELECT SERVERPROPERTY('MachineName')", RejectionReason.FunctionNotAllowed },
        { "SELECT HOST_NAME(), SUSER_SNAME()", RejectionReason.FunctionNotAllowed },
        { "SELECT CONNECTIONPROPERTY('client_net_address')", RejectionReason.FunctionNotAllowed },
        { "SELECT HAS_PERMS_BY_NAME(NULL, NULL, 'CONTROL SERVER')", RejectionReason.FunctionNotAllowed },
        { "SELECT IS_SRVROLEMEMBER('sysadmin')", RejectionReason.FunctionNotAllowed },
        { "SELECT SESSION_CONTEXT(N'key')", RejectionReason.FunctionNotAllowed },
        { "SELECT Name FROM rental.Stations WHERE Name = SOME_NEW_FUNCTION(1)", RejectionReason.FunctionNotAllowed },
        { "SELECT @@VERSION", RejectionReason.FunctionNotAllowed },
        { "SELECT @@SERVERNAME", RejectionReason.FunctionNotAllowed },
        { "SELECT CURRENT_USER", RejectionReason.FunctionNotAllowed },
        { "SELECT SYSTEM_USER, SESSION_USER", RejectionReason.FunctionNotAllowed },
        { "SELECT {fn DATABASE()}", RejectionReason.FunctionNotAllowed },
        { "SELECT Name FROM rental.Stations OPTION (MAXDOP 0)", RejectionReason.QueryHint },
        { "SELECT Name FROM rental.Stations OPTION (RECOMPILE, MAX_GRANT_PERCENT = 100)", RejectionReason.QueryHint },
        { "SELECT Name FROM rental.Stations OPTION (QUERYTRACEON 9481)", RejectionReason.QueryHint },
        { "SELECT Name FROM rental.Stations OPTION (USE HINT('ENABLE_PARALLEL_PLAN_PREFERENCE'))", RejectionReason.QueryHint },
        { "SELECT s.Name FROM rental.Stations s JOIN rental.Bikes b ON b.HomeStationId = s.StationId OPTION (LOOP JOIN, FORCE ORDER)", RejectionReason.QueryHint },
        { "SELECT Name FROM rental.Stations OPTION (TABLE HINT(rental.Stations, TABLOCKX))", RejectionReason.QueryHint },
    };

    [Theory]
    [MemberData(nameof(NamesTheDatabaseReadsDifferently))]
    [MemberData(nameof(FunctionsAndHints))]
    [MemberData(nameof(DataChanges))]
    [MemberData(nameof(SchemaChangesAndCommands))]
    [MemberData(nameof(StatementCountAndCommentTricks))]
    [MemberData(nameof(SourcesOutsideThePolicy))]
    [MemberData(nameof(MaskedColumnLeaks))]
    public void Anything_else_is_rejected_with_its_reason(string sql, RejectionReason expected)
    {
        var result = TestPolicy.Validator().Validate(sql);

        Assert.False(result.IsValid, "The statement was accepted.");
        Assert.Equal(expected, result.Reason);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.Null(result.Statement);
    }

    [Fact]
    public void A_statement_longer_than_the_limit_is_rejected_without_parsing()
    {
        var options = TestPolicy.Options();
        options.MaxStatementLength = 100;
        var sql = "SELECT '" + new string('x', 200) + "'";

        var result = TestPolicy.Validator(options).Validate(sql);

        Assert.Equal(RejectionReason.StatementTooLong, result.Reason);
        Assert.DoesNotContain("xxx", result.Normalized);
    }

    [Fact]
    public void The_rejection_names_the_statement_kind()
    {
        var result = TestPolicy.Validator().Validate("DROP TABLE rental.Stations");

        Assert.Contains("DropTable", result.Message);
    }

    [Fact]
    public void Every_reason_has_a_snake_case_code()
    {
        Assert.Equal("not_a_select", RejectionReason.NotASelect.ToCode());
        Assert.Equal("select_into", RejectionReason.SelectInto.ToCode());
        Assert.All(Enum.GetValues<RejectionReason>(), reason => Assert.Matches("^[a-z]+(_[a-z]+)*$", reason.ToCode()));
    }
}
