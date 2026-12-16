namespace McpSqlServer.Validation;

/// <summary>Why a tool call was refused. The snake case name is the stable code sent to the client and the audit log.</summary>
public enum RejectionReason
{
    EmptyStatement,
    StatementTooLong,
    ParseError,
    MultipleBatches,
    MultipleStatements,
    NotASelect,
    SelectInto,
    UnsupportedClause,
    VariableAssignment,
    LinkedServer,
    CrossDatabase,
    Openrowset,
    ExternalDataSource,
    TableSourceNotAllowed,
    UnqualifiedTable,
    SchemaNotAllowed,
    UserFunction,
    FunctionNotAllowed,
    IdentifierNotAllowed,
    QueryHint,
    SequenceAccess,
    TableHint,
    DeniedColumn,
    OrderByPosition,
    InvalidParameter,
    InvalidArgument,
    RowLimit,
    TableNotFound,
    Timeout,
    PermissionDenied,
    SqlError,
    ToolFailed,
}

public static class RejectionReasonExtensions
{
    private static readonly Dictionary<RejectionReason, string> Codes = Enum.GetValues<RejectionReason>()
        .ToDictionary(reason => reason, reason => ToSnakeCase(reason.ToString()));

    public static string ToCode(this RejectionReason reason) => Codes[reason];

    private static string ToSnakeCase(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
