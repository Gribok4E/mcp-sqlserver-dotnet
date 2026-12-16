using McpSqlServer.Validation;

namespace McpSqlServer.Audit;

/// <summary>Collects the audit fields of one tool call while the tool runs.</summary>
public sealed class AuditScope
{
    public string? Statement { get; set; }

    public int? RowCount { get; set; }

    public string? Outcome { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Marks the call as refused and returns the exception that reports it to the client.</summary>
    public ToolCallException Reject(RejectionReason reason, string message) => Fail(AuditOutcome.Rejected, reason, message);

    /// <summary>Marks the call as failed in the database and returns the exception that reports it to the client.</summary>
    public ToolCallException Error(RejectionReason reason, string message) => Fail(AuditOutcome.Error, reason, message);

    private ToolCallException Fail(string outcome, RejectionReason reason, string message)
    {
        Outcome = outcome;
        Reason = reason.ToCode();
        RowCount = null;
        return new ToolCallException(reason, message);
    }
}
