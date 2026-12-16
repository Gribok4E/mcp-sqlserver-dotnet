using McpSqlServer.Schema;

namespace McpSqlServer.UnitTests;

public sealed class SchemaReaderTests
{
    [Theory]
    [InlineData("int", 4, 10, 0, "int")]
    [InlineData("nvarchar", 200, 0, 0, "nvarchar(100)")]
    [InlineData("nvarchar", -1, 0, 0, "nvarchar(max)")]
    [InlineData("varchar", 30, 0, 0, "varchar(30)")]
    [InlineData("varbinary", -1, 0, 0, "varbinary(max)")]
    [InlineData("decimal", 5, 8, 2, "decimal(8,2)")]
    [InlineData("datetime2", 6, 19, 0, "datetime2(0)")]
    [InlineData("date", 3, 10, 0, "date")]
    public void Column_types_are_written_like_in_a_table_definition(string name, short maxLength, byte precision, byte scale, string expected)
    {
        Assert.Equal(expected, SchemaReader.FormatType(name, maxLength, precision, scale));
    }
}
