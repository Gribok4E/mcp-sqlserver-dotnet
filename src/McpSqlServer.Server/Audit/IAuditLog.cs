namespace McpSqlServer.Audit;

/// <summary>Receives exactly one record for every tool call, also for refused and failed calls.</summary>
public interface IAuditLog
{
    void Write(AuditRecord record);
}
