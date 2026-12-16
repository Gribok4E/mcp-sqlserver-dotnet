using System.Net;
using Microsoft.Data.SqlClient;

namespace McpSqlServer.IntegrationTests;

public sealed class HealthTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Live_and_ready_answer_200_when_the_database_is_reachable()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);
        using var client = app.CreateClient();

        var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ready_answers_503_with_a_fixed_text_when_the_login_fails()
    {
        var wrong = new SqlConnectionStringBuilder(sql.ReaderConnectionString) { Password = "Wrong_passw0rd_for_test", Pooling = false }.ConnectionString;
        await using var app = new McpApp(wrong);
        using var client = app.CreateClient();

        var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        var call = await app.CallAsync("run_query", new { sql = "SELECT 1" });

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(call.IsError);
        Assert.Equal("sql_error: SQL Server returned error 18456.", call.Text);
    }

    [Fact]
    public async Task A_request_for_another_host_name_is_refused()
    {
        await using var app = new McpApp(sql.ReaderConnectionString);
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Host = "attacker.example";

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
