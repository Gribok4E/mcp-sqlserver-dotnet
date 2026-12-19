using System.Data;
using System.Text.Json;
using McpSqlServer.Audit;
using McpSqlServer.Execution;
using McpSqlServer.Validation;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace McpSqlServer.UnitTests;

public sealed class ParameterBinderTests
{
    [Fact]
    public void Json_values_become_typed_parameters()
    {
        using var command = new SqlCommand();

        var problem = ParameterBinder.Bind(command, Parse("""{ "name": "Mill Park", "@count": 5, "huge": 5000000000, "price": 1.25, "big": 1e300, "on": true, "off": false, "nothing": null }"""));

        Assert.Null(problem);
        Assert.Equal(8, command.Parameters.Count);
        AssertParameter(command, "@name", SqlDbType.NVarChar, "Mill Park");
        AssertParameter(command, "@count", SqlDbType.Int, 5);
        AssertParameter(command, "@huge", SqlDbType.BigInt, 5000000000L);
        AssertParameter(command, "@price", SqlDbType.Decimal, 1.25m);
        AssertParameter(command, "@big", SqlDbType.Float, 1e300);
        AssertParameter(command, "@on", SqlDbType.Bit, true);
        AssertParameter(command, "@off", SqlDbType.Bit, false);
        AssertParameter(command, "@nothing", SqlDbType.NVarChar, DBNull.Value);
    }

    [Fact]
    public void An_injection_attempt_stays_a_value()
    {
        using var command = new SqlCommand("SELECT Name FROM rental.Stations WHERE Name = @name");
        const string Attack = "x'; DROP TABLE rental.Stations; --";

        var problem = ParameterBinder.Bind(command, Parse(JsonSerializer.Serialize(new { name = Attack })));

        Assert.Null(problem);
        Assert.Equal(Attack, command.Parameters["@name"].Value);
        Assert.DoesNotContain("DROP", command.CommandText);
    }

    [Fact]
    public void A_long_string_uses_the_max_size()
    {
        using var command = new SqlCommand();

        ParameterBinder.Bind(command, Parse(JsonSerializer.Serialize(new { text = new string('x', 5000) })));

        Assert.Equal(-1, command.Parameters["@text"].Size);
    }

    [Theory]
    [InlineData("""{ "bad name": 1 }""", "not valid")]
    [InlineData("""{ "a;DROP": 1 }""", "not valid")]
    [InlineData("""{ "@@x": 1 }""", "not valid")]
    [InlineData("""{ "": 1 }""", "not valid")]
    [InlineData("""{ "a\n": 1 }""", "not valid")]
    [InlineData("""{ "list": [1, 2] }""", "must be a string")]
    [InlineData("""{ "item": { "a": 1 } }""", "must be a string")]
    [InlineData("""{ "id": 1, "@ID": 2 }""", "given twice")]
    public void A_bad_parameter_is_reported(string json, string expected)
    {
        using var command = new SqlCommand();

        var problem = ParameterBinder.Bind(command, Parse(json));

        Assert.Contains(expected, problem);
    }

    [Fact]
    public void Too_many_parameters_are_reported()
    {
        using var command = new SqlCommand();
        var parameters = Enumerable.Range(0, ParameterBinder.MaxParameters + 1).ToDictionary(i => $"p{i}", i => JsonSerializer.SerializeToElement(i));

        Assert.Contains("At most", ParameterBinder.Bind(command, parameters));
    }

    [Fact]
    public void No_parameters_is_fine()
    {
        using var command = new SqlCommand();

        Assert.Null(ParameterBinder.Bind(command, null));
        Assert.Empty(command.Parameters);
    }

    [Fact]
    public void Declarations_hold_names_and_types_but_no_values()
    {
        using var command = new SqlCommand();
        ParameterBinder.Bind(command, Parse("""{ "name": "Mill Park", "count": 5, "huge": 5000000000, "price": 1.25, "ratio": 1e300, "on": true, "nothing": null }"""));

        var declarations = ParameterBinder.Declare(command.Parameters);

        Assert.Equal("DECLARE @name nvarchar(4000), @count int, @huge bigint, @price decimal(38,2), @ratio float, @on bit, @nothing nvarchar(4000);\n", declarations);
    }

    [Fact]
    public void No_parameters_need_no_declaration()
    {
        using var command = new SqlCommand();

        Assert.Equal(string.Empty, ParameterBinder.Declare(command.Parameters));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_parameters_are_rejected_before_opening_a_connection(bool explain)
    {
        var service = new QueryService(
            TestPolicy.Validator(),
            new UnexpectedConnectionFactory(),
            Options.Create(TestPolicy.Options()),
            NullLogger<QueryService>.Instance);
        var parameters = Parse("""{"value":[]}""");
        var audit = new AuditScope();
        var cancellation = TestContext.Current.CancellationToken;

        var error = await Assert.ThrowsAsync<ToolCallException>(async () =>
        {
            if (explain)
            {
                await service.ExplainAsync(audit, "SELECT 1", parameters, cancellation);
            }
            else
            {
                await service.RunAsync(audit, "SELECT 1", parameters, 0, null, cancellation);
            }
        });

        Assert.Equal(RejectionReason.InvalidParameter, error.Reason);
    }

    private sealed class UnexpectedConnectionFactory : ISqlConnectionFactory
    {
        public Task<SqlConnection> OpenAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Invalid parameters must not open a connection.");
    }

    private static Dictionary<string, JsonElement> Parse(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static void AssertParameter(SqlCommand command, string name, SqlDbType type, object value)
    {
        var parameter = command.Parameters[name];
        Assert.Equal(type, parameter.SqlDbType);
        Assert.Equal(value, parameter.Value);
    }
}
