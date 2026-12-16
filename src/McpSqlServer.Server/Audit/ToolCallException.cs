using McpSqlServer.Validation;

namespace McpSqlServer.Audit;

/// <summary>An expected tool failure. Its message is safe to show to the client and starts with the reason code.</summary>
public sealed class ToolCallException(RejectionReason reason, string message) : Exception($"{reason.ToCode()}: {message}")
{
    public RejectionReason Reason { get; } = reason;
}
