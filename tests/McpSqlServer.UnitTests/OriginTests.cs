using Microsoft.AspNetCore.Http;

namespace McpSqlServer.UnitTests;

public sealed class OriginTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("http://localhost", true)]
    [InlineData("https://LOCALHOST:8443", true)]
    [InlineData("http://127.0.0.1:8083", true)]
    [InlineData("https://[::1]:443", true)]
    [InlineData("http://[::1]", true)]
    [InlineData("https://example.org", false)]
    [InlineData("http://localhost.example.org", false)]
    [InlineData("http://localhost/path", false)]
    [InlineData("http://user@localhost", false)]
    [InlineData("ftp://localhost", false)]
    [InlineData("null", false)]
    [InlineData("", false)]
    [InlineData("http://127.1", false)]
    [InlineData("http://localhost:65536", false)]
    public async Task Only_local_http_origins_are_allowed(string? origin, bool allowed)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/mcp";
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        await Program.CheckOriginAsync(context, next =>
        {
            next.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        Assert.Equal(allowed ? StatusCodes.Status204NoContent : StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task Multiple_origins_are_rejected()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/mcp";
        context.Request.Headers.Origin = new[] { "http://localhost", "https://127.0.0.1" };

        await Program.CheckOriginAsync(context, _ => Task.CompletedTask);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }
}
