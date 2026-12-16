using McpSqlServer.Validation;

namespace McpSqlServer.UnitTests;

public sealed class StatementNormalizerTests
{
    [Theory]
    [InlineData("SELECT  *\n\tFROM rental.Stations", "SELECT * FROM rental.Stations")]
    [InlineData("SELECT Name FROM rental.Stations WHERE Name = 'Mill Park' AND Capacity > 10", "SELECT Name FROM rental.Stations WHERE Name = ? AND Capacity > ?")]
    [InlineData("SELECT N'secret', 0x0A, 1.5, 2e3, $4", "SELECT ?, ?, ?, ?, ?")]
    [InlineData("SELECT 1 /* hidden */ -- note", "SELECT ?")]
    [InlineData("SELECT Name FROM rental.Stations WHERE StationId = @id", "SELECT Name FROM rental.Stations WHERE StationId = @id")]
    [InlineData("DELETE FROM rental.Rentals WHERE Cost > 100", "DELETE FROM rental.Rentals WHERE Cost > ?")]
    public void Literals_comments_and_extra_spaces_are_removed(string sql, string expected)
    {
        Assert.Equal(expected, StatementNormalizer.Normalize(sql));
    }

    [Fact]
    public void A_long_statement_is_cut()
    {
        var sql = "SELECT " + string.Join(", ", Enumerable.Range(0, 1000).Select(i => $"Column{i}"));

        var normalized = StatementNormalizer.Normalize(sql);

        Assert.Equal(2003, normalized.Length);
        Assert.EndsWith("...", normalized);
    }

    [Fact]
    public void A_rejected_statement_still_gets_audit_text_without_values()
    {
        var result = TestPolicy.Validator().Validate("UPDATE crm.Customers SET Email = 'someone@example.com'");

        Assert.False(result.IsValid);
        Assert.Equal("UPDATE crm.Customers SET Email = ?", result.Normalized);
    }
}
