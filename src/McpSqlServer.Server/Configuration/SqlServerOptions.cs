using System.ComponentModel.DataAnnotations;

namespace McpSqlServer.Configuration;

public sealed class SqlServerOptions
{
    /// <summary>Connection string of the read-only login. It comes from <c>ConnectionStrings:SqlServer</c>.</summary>
    [Required(ErrorMessage = "ConnectionStrings:SqlServer is required.")]
    public string ConnectionString { get; set; } = string.Empty;
}
