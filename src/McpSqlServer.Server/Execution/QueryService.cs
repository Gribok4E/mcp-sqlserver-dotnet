using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpSqlServer.Audit;
using McpSqlServer.Configuration;
using McpSqlServer.Tools;
using McpSqlServer.Validation;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace McpSqlServer.Execution;

/// <summary>Runs a client statement through every safety layer: validation, parameters, limits, masking and rollback.</summary>
internal sealed partial class QueryService(
    IStatementValidator validator,
    ISqlConnectionFactory connections,
    IOptions<SafetyOptions> options,
    ILogger<QueryService> logger)
{
    private readonly SafetyOptions _options = options.Value;

    #region Run

    /// <remarks>
    /// The statement runs inside a transaction that is always rolled back.
    /// Reading stops after the page, so the database does not produce rows nobody asked for.
    /// </remarks>
    public async Task<QueryResult> RunAsync(
        AuditScope audit,
        string? sql,
        IReadOnlyDictionary<string, JsonElement>? parameters,
        int offset,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var statement = Validate(audit, sql);

        if (offset < 0 || pageSize < 1)
        {
            throw audit.Reject(RejectionReason.InvalidArgument, "offset must be 0 or more and pageSize must be 1 or more.");
        }

        if (offset >= _options.MaxRows)
        {
            throw audit.Reject(RejectionReason.RowLimit, $"One query can return at most {_options.MaxRows} rows. Narrow the query instead of paging further.");
        }

        var take = Math.Min(Math.Min(pageSize ?? _options.DefaultPageSize, _options.MaxPageSize), _options.MaxRows - offset);

        await using var command = CreateCommand(audit, statement, parameters);
        using var deadline = StartDeadline(cancellationToken);
        try
        {
            await using var connection = await connections.OpenAsync(deadline.Token);
            command.Connection = connection;
            await SetOptionAsync(connection, string.Create(CultureInfo.InvariantCulture, $"SET TEXTSIZE {(_options.MaxCellCharacters + 1) * 2}"), deadline.Token);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, deadline.Token);
            try
            {
                command.Transaction = transaction;
                var result = await ReadPageAsync(command, statement, offset, take, deadline.Token);
                audit.RowCount = result.RowCount;
                return result;
            }
            finally
            {
                await RollBackAsync(transaction);
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception, deadline, cancellationToken))
        {
            throw Failed(audit, exception, deadline);
        }
    }

    /// <remarks>
    /// <c>SET TEXTSIZE</c> makes SQL Server send only a little more than the cell limit of a large value.
    /// After a cut value the rest of it is still on the wire. An async read would keep all of it in memory until the row ends,
    /// so the reader moves on with a blocking read there. The command is cancelled at the end, so nothing is left to drain.
    /// </remarks>
    private async Task<QueryResult> ReadPageAsync(SqlCommand command, ValidatedStatement statement, int offset, int take, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult | CommandBehavior.SequentialAccess, cancellationToken);

        var columns = new List<ResultColumn>(reader.FieldCount);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var name = reader.GetName(i);
            columns.Add(new ResultColumn(name, reader.GetDataTypeName(i), statement.MaskedColumns.Contains(name)));
        }

        await using var cancelOnDeadline = cancellationToken.Register(command.Cancel);

        for (var skipped = 0; skipped < offset; skipped++)
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new QueryResult(columns, [], 0, offset, null, false, 0);
            }
        }

        var rows = new List<IReadOnlyList<JsonNode?>>(take);
        var cells = new CellConverter(_options.MaxCellCharacters);
        var cutBefore = 0;

        async ValueTask<bool> NextRowAsync()
        {
            var leftCutValue = cells.Truncated != cutBefore;
            cutBefore = cells.Truncated;
            return leftCutValue ? reader.Read() : await reader.ReadAsync(cancellationToken);
        }

        while (rows.Count < take && cells.Characters < _options.MaxResponseCharacters && await NextRowAsync())
        {
            var row = new JsonNode?[columns.Count];
            for (var i = 0; i < columns.Count; i++)
            {
                row[i] = columns[i].Masked ? JsonValue.Create(CellConverter.Mask)
                    : !CellConverter.IsSupported(columns[i].Type) ? JsonValue.Create(CellConverter.Unsupported)
                    : cells.Read(reader, i, columns[i].Type);
            }

            rows.Add(row);
        }

        var pageIsFull = rows.Count == take || cells.Characters >= _options.MaxResponseCharacters;
        var hasMore = pageIsFull && await NextRowAsync();
        command.Cancel();

        var end = offset + rows.Count;
        var limitReached = hasMore && end >= _options.MaxRows;
        return new QueryResult(columns, rows, rows.Count, offset, hasMore && !limitReached ? end : null, limitReached, cells.Truncated);
    }

    #endregion

    #region Explain

    /// <remarks>
    /// The plan is asked for with <c>SET SHOWPLAN_XML ON</c>, so SQL Server compiles the statement and does not run it.
    /// Parameters are declared by name and type only. Their values are not sent, so the plan is the one for unknown values.
    /// </remarks>
    public async Task<QueryPlan> ExplainAsync(
        AuditScope audit,
        string? sql,
        IReadOnlyDictionary<string, JsonElement>? parameters,
        CancellationToken cancellationToken)
    {
        var statement = Validate(audit, sql);

        await using var command = CreateCommand(audit, statement, parameters);
        command.CommandText = ParameterBinder.Declare(command.Parameters) + statement.Sql;
        command.Parameters.Clear();

        using var deadline = StartDeadline(cancellationToken);
        try
        {
            await using var connection = await connections.OpenAsync(deadline.Token);
            command.Connection = connection;

            await SetOptionAsync(connection, "SET SHOWPLAN_XML ON", deadline.Token);
            try
            {
                var xml = new StringBuilder();
                await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, deadline.Token))
                {
                    while (await reader.ReadAsync(deadline.Token))
                    {
                        xml.Append(reader.GetString(0));
                    }
                }

                if (xml.Length == 0)
                {
                    throw audit.Error(RejectionReason.SqlError, "SQL Server returned no plan for this statement.");
                }

                var plan = PlanParser.Parse(xml.ToString());
                audit.RowCount = plan.Operators.Count;
                return plan;
            }
            finally
            {
                await ResetShowplanAsync(connection);
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception, deadline, cancellationToken))
        {
            throw Failed(audit, exception, deadline);
        }
    }

    private async Task SetOptionAsync(SqlConnection connection, string text, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(text, connection) { CommandTimeout = _options.CommandTimeoutSeconds };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A connection that keeps SHOWPLAN on would stop running statements, so it is thrown away when the reset fails.</summary>
    private async Task ResetShowplanAsync(SqlConnection connection)
    {
        try
        {
            await SetOptionAsync(connection, "SET SHOWPLAN_XML OFF", CancellationToken.None);
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            LogCleanupFailed(logger, "SET SHOWPLAN_XML OFF", exception.Message);
            SqlConnection.ClearPool(connection);
        }
    }

    #endregion

    private ValidatedStatement Validate(AuditScope audit, string? sql)
    {
        var result = validator.Validate(sql ?? string.Empty);
        audit.Statement = result.Normalized;
        return result.Statement ?? throw audit.Reject(result.Reason!.Value, result.Message!);
    }

    private SqlCommand CreateCommand(AuditScope audit, ValidatedStatement statement, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        var command = new SqlCommand(statement.Sql)
        {
            CommandType = CommandType.Text,
            CommandTimeout = _options.CommandTimeoutSeconds,
        };

        if (ParameterBinder.Bind(command, parameters) is { } problem)
        {
            command.Dispose();
            throw audit.Reject(RejectionReason.InvalidParameter, problem);
        }

        return command;
    }

    /// <summary>One deadline for the whole call. The command timeout alone does not cover the time spent reading rows.</summary>
    private CancellationTokenSource StartDeadline(CancellationToken cancellationToken)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.CommandTimeoutSeconds));
        return deadline;
    }

    private static bool IsDatabaseFailure(Exception exception, CancellationTokenSource deadline, CancellationToken caller) =>
        exception is SqlException || (exception is OperationCanceledException && deadline.IsCancellationRequested && !caller.IsCancellationRequested);

    private ToolCallException Failed(AuditScope audit, Exception exception, CancellationTokenSource deadline)
    {
        if (exception is not SqlException sqlException || deadline.IsCancellationRequested)
        {
            LogSqlError(logger, -2, 0, 0, RejectionReason.Timeout.ToCode());
            return audit.Error(RejectionReason.Timeout, SqlErrorMapper.TimeoutMessage(_options.CommandTimeoutSeconds));
        }

        var (reason, message) = SqlErrorMapper.Map(sqlException, _options.CommandTimeoutSeconds);
        LogSqlError(logger, sqlException.Number, sqlException.Class, sqlException.State, reason.ToCode());
        return audit.Error(reason, message);
    }

    private async Task RollBackAsync(SqlTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            LogCleanupFailed(logger, "rollback", exception.Message);
        }
    }

    [LoggerMessage(EventId = 2000, Level = LogLevel.Warning, Message = "SQL Server error {Number} (class {Class}, state {State}) reported to the client as {Reason}")]
    private static partial void LogSqlError(ILogger logger, int number, byte @class, byte state, string reason);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning, Message = "Cleanup step '{Step}' failed: {Detail}")]
    private static partial void LogCleanupFailed(ILogger logger, string step, string detail);
}
