using McpSqlServer.Audit;
using McpSqlServer.Configuration;
using McpSqlServer.Execution;
using McpSqlServer.Schema;
using McpSqlServer.Tools;
using McpSqlServer.Validation;
using Microsoft.Extensions.Options;

namespace McpSqlServer;

internal static class ServiceRegistration
{
    public const string ServerName = "mcp-sqlserver-dotnet";

    private const string Instructions =
        "Read-only access to one SQL Server database. Use list_schemas, list_tables and describe_table to learn the schema, " +
        "then run_query with a single SELECT. Pass values as parameters. Columns marked as masked return '***'. " +
        "A refused call returns an error that starts with a reason code.";

    /// <summary>Registers the options, the safety pipeline and the MCP server with its tools. The caller adds the transport.</summary>
    public static IMcpServerBuilder AddMcpSqlServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SafetyOptions>()
            .Bind(configuration.GetSection(SafetyOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SafetyOptions>, SafetyOptionsValidator>();

        services.AddOptions<SqlServerOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString("SqlServer") ?? string.Empty)
            .ValidateDataAnnotations()
            .Validate(SqlServerOptionsRules.IsParsable, "ConnectionStrings:SqlServer is not a valid SQL Server connection string.")
            .ValidateOnStart();

        services.AddSingleton<IAccessPolicy, AccessPolicy>();
        services.AddSingleton<IStatementValidator, StatementValidator>();
        services.AddSingleton<ISqlConnectionFactory, SqlConnectionFactory>();
        services.AddSingleton<IAuditLog, LoggerAuditLog>();
        services.AddSingleton<QueryService>();
        services.AddSingleton<SchemaReader>();

        return services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = ServerName, Version = typeof(ServiceRegistration).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" };
                options.ServerInstructions = Instructions;
            })
            .WithTools<DatabaseTools>()
            .WithRequestFilters(filters => filters.AddCallToolFilter(AuditFilter.Wrap));
    }
}
