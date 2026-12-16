using McpSqlServer.Validation;
using Microsoft.Data.SqlClient;

namespace McpSqlServer.Execution;

/// <summary>Maps a SQL Server error to a reason code and a message that is safe to show to the client.</summary>
/// <remarks>
/// Only errors whose text repeats names from the caller's own statement are passed on.
/// Other messages can contain data, for example a failed conversion prints the value, so they get a fixed text.
/// </remarks>
internal static class SqlErrorMapper
{
    private const int TimeoutNumber = -2;

    private static readonly HashSet<int> PermissionNumbers = [229, 230, 262, 297, 300, 916, 1088, 3701, 4701, 15247];

    private static readonly HashSet<int> NameNumbers = [137, 207, 208, 209, 4104, 8120];

    public static (RejectionReason Reason, string Message) Map(SqlException exception, int timeoutSeconds) => exception.Number switch
    {
        TimeoutNumber => (RejectionReason.Timeout, TimeoutMessage(timeoutSeconds)),
        _ when PermissionNumbers.Contains(exception.Number) => (RejectionReason.PermissionDenied, "The database login is not allowed to do this."),
        _ when NameNumbers.Contains(exception.Number) => (RejectionReason.SqlError, exception.Errors[0].Message),
        _ => (RejectionReason.SqlError, $"SQL Server returned error {exception.Number}."),
    };

    public static string TimeoutMessage(int timeoutSeconds) => $"The query ran longer than {timeoutSeconds} seconds and was stopped.";
}
