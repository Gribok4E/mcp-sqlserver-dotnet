using McpSqlServer.Audit;
using Microsoft.Extensions.Logging;

namespace McpSqlServer.UnitTests;

public sealed class LoggerAuditLogTests
{
    [Fact]
    public void One_record_becomes_one_structured_log_entry_with_exactly_the_audit_fields()
    {
        var provider = new CapturingProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var log = new LoggerAuditLog(factory);

        log.Write(new AuditRecord("run_query", "SELECT * FROM rental.Stations WHERE Name = ?", 12, 34, AuditOutcome.Ok, null));

        var entry = Assert.Single(provider.Entries);
        Assert.Equal(LoggerAuditLog.Category, entry.Category);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(1000, entry.EventId.Id);
        Assert.Equal(
            ["DurationMs", "Outcome", "Reason", "RowCount", "Statement", "Tool"],
            entry.Fields.Keys.Where(key => key != "{OriginalFormat}").Order());
        Assert.Equal("run_query", entry.Fields["Tool"]);
        Assert.Equal("ok", entry.Fields["Outcome"]);
        Assert.Equal(12, entry.Fields["RowCount"]);
        Assert.Equal(34L, entry.Fields["DurationMs"]);
        Assert.Null(entry.Fields["Reason"]);
    }

    [Fact]
    public void A_rejection_keeps_its_reason()
    {
        var provider = new CapturingProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));

        new LoggerAuditLog(factory).Write(new AuditRecord("run_query", "DROP TABLE rental.Stations", null, 1, AuditOutcome.Rejected, "not_a_select"));

        var entry = Assert.Single(provider.Entries);
        Assert.Equal("rejected", entry.Fields["Outcome"]);
        Assert.Equal("not_a_select", entry.Fields["Reason"]);
        Assert.Null(entry.Fields["RowCount"]);
    }

    private sealed record Entry(string Category, LogLevel Level, EventId EventId, Dictionary<string, object?> Fields);

    private sealed class CapturingProvider : ILoggerProvider
    {
        public List<Entry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(string category, List<Entry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> pairs ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value) : [];
            entries.Add(new Entry(category, logLevel, eventId, fields));
        }
    }
}
