namespace McpSqlServer.Audit;

/// <summary>One line of the audit log for one tool call. It never holds result data.</summary>
/// <param name="Tool">The tool name the client asked for.</param>
/// <param name="Statement">The normalized statement, or null for tools that take no SQL.</param>
/// <param name="RowCount">Rows returned to the client, or null when the call failed.</param>
/// <param name="Outcome"><c>ok</c>, <c>rejected</c> or <c>error</c>.</param>
/// <param name="Reason">The rejection or error code, or null for <c>ok</c>.</param>
public sealed record AuditRecord(string Tool, string? Statement, int? RowCount, long DurationMs, string Outcome, string? Reason);

public static class AuditOutcome
{
    public const string Ok = "ok";
    public const string Rejected = "rejected";
    public const string Error = "error";
}
