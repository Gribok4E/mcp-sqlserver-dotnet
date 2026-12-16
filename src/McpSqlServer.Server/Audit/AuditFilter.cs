using System.Diagnostics;
using System.Text.Json;
using McpSqlServer.Validation;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpSqlServer.Audit;

/// <summary>Wraps every tool call: writes its audit record and turns a refusal into an error result for the client.</summary>
internal static partial class AuditFilter
{
    private const string ScopeKey = "McpSqlServer.AuditScope";

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Wrap(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            var audit = context.Services!.GetRequiredService<IAuditLog>();
            var scope = new AuditScope();
            context.Items[ScopeKey] = scope;
            var started = Stopwatch.GetTimestamp();
            var failed = true;

            try
            {
                var result = await next(context, cancellationToken);
                failed = result.IsError == true;
                return failed && scope.Outcome is null ? Unexpected() : result;
            }
            catch (ToolCallException exception)
            {
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = exception.Message }] };
            }
            catch (Exception exception) when (exception is ArgumentException or JsonException)
            {
                return Unexpected();
            }
            catch (Exception exception) when (exception is not McpException and not OperationCanceledException)
            {
                LogToolFailed(context.Services!.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuditFilter)), exception, ToolName(context));
                return Unexpected();
            }
            finally
            {
                var outcome = failed ? scope.Outcome ?? AuditOutcome.Error : AuditOutcome.Ok;
                var reason = failed ? scope.Reason ?? RejectionReason.ToolFailed.ToCode() : null;
                audit.Write(new AuditRecord(
                    ToolName(context),
                    scope.Statement,
                    failed ? null : scope.RowCount,
                    (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    outcome,
                    reason));
            }
        };

    [LoggerMessage(EventId = 1001, Level = LogLevel.Error, Message = "Tool {Tool} failed with an unexpected exception")]
    private static partial void LogToolFailed(ILogger logger, Exception exception, string? tool);

    /// <summary>The tool name as the client sent it, cut to 100 characters because no rule limits it before.</summary>
    private static string ToolName(RequestContext<CallToolRequestParams> context) =>
        context.Params?.Name is { } name ? (name.Length <= 100 ? name : name[..100] + "...") : "<unknown>";

    /// <summary>Arguments that do not fit the tool and unexpected exceptions get a fixed text with a reason code.</summary>
    private static CallToolResult Unexpected() => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = $"{RejectionReason.ToolFailed.ToCode()}: The call failed. Check the names and types of the arguments." }],
    };

    public static AuditScope Scope(RequestContext<CallToolRequestParams> context) =>
        context.Items.TryGetValue(ScopeKey, out var scope) && scope is AuditScope found ? found : new AuditScope();
}
