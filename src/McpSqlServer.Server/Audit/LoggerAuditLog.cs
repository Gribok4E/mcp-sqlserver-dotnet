namespace McpSqlServer.Audit;

/// <inheritdoc />
/// <remarks>Writes to the log category <c>McpSqlServer.Audit</c>, so the records can be routed apart from other logs.</remarks>
internal sealed partial class LoggerAuditLog(ILoggerFactory loggerFactory) : IAuditLog
{
    public const string Category = "McpSqlServer.Audit";

    private readonly ILogger _logger = loggerFactory.CreateLogger(Category);

    public void Write(AuditRecord record) =>
        LogCall(_logger, record.Tool, record.Outcome, record.Reason, record.RowCount, record.DurationMs, record.Statement);

    [LoggerMessage(EventId = 1000, EventName = "ToolCall", Level = LogLevel.Information,
        Message = "Tool call {Tool} {Outcome} reason={Reason} rows={RowCount} durationMs={DurationMs} statement={Statement}")]
    private static partial void LogCall(ILogger logger, string tool, string outcome, string? reason, int? rowCount, long durationMs, string? statement);
}
