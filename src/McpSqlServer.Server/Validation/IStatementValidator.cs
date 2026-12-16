namespace McpSqlServer.Validation;

/// <summary>Decides if a statement is one read-only SELECT that stays inside the access policy.</summary>
public interface IStatementValidator
{
    /// <remarks>It never throws for bad SQL. A refused statement comes back with a reason and a message for the client.</remarks>
    ValidationResult Validate(string sql);
}

/// <summary>A statement that passed validation.</summary>
/// <param name="Sql">The text to send to the database.</param>
/// <param name="Normalized">The text for the audit log: no comments, no literal values, single spaces.</param>
/// <param name="MaskedColumns">Result column names whose values must be replaced before they leave the server.</param>
public sealed record ValidatedStatement(string Sql, string Normalized, IReadOnlySet<string> MaskedColumns);

public sealed record ValidationResult
{
    private ValidationResult()
    {
    }

    public ValidatedStatement? Statement { get; private init; }

    public RejectionReason? Reason { get; private init; }

    public string? Message { get; private init; }

    /// <summary>Audit text of the statement. It is set for accepted and for refused statements.</summary>
    public string Normalized { get; private init; } = string.Empty;

    public bool IsValid => Statement is not null;

    public static ValidationResult Accepted(ValidatedStatement statement) =>
        new() { Statement = statement, Normalized = statement.Normalized };

    public static ValidationResult Rejected(RejectionReason reason, string message, string normalized) =>
        new() { Reason = reason, Message = message, Normalized = normalized };
}
