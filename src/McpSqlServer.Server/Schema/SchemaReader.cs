using System.Data;
using System.Globalization;
using System.Text.Json;
using McpSqlServer.Audit;
using McpSqlServer.Configuration;
using McpSqlServer.Execution;
using McpSqlServer.Tools;
using McpSqlServer.Validation;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace McpSqlServer.Schema;

/// <summary>Reads schema, table, column, key and index data from the catalog views, for allowed schemas only.</summary>
/// <remarks>Every query has fixed text. Names from the client go in as parameters.</remarks>
internal sealed partial class SchemaReader(
    ISqlConnectionFactory connections,
    IAccessPolicy policy,
    IOptions<SafetyOptions> options,
    ILogger<SchemaReader> logger)
{
    private const string SchemasSql = """
        SELECT s.name,
               (SELECT COUNT(*) FROM sys.tables t WHERE t.schema_id = s.schema_id) AS table_count,
               (SELECT COUNT(*) FROM sys.views v WHERE v.schema_id = s.schema_id) AS view_count
        FROM sys.schemas s
        WHERE s.name IN (SELECT value FROM OPENJSON(@schemas))
        ORDER BY s.name;
        """;

    private const string TablesSql = """
        SELECT s.name AS schema_name,
               o.name,
               o.type,
               (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = o.object_id AND p.index_id IN (0, 1)) AS row_count
        FROM sys.objects o
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        WHERE o.type IN ('U', 'V')
          AND s.name IN (SELECT value FROM OPENJSON(@schemas))
          AND (@schema IS NULL OR s.name = @schema)
        ORDER BY s.name, o.name
        OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
        """;

    private const string DescribeSql = """
        DECLARE @id int, @type char(2), @schema_name sysname, @table_name sysname;

        SELECT @id = o.object_id, @type = o.type, @schema_name = s.name, @table_name = o.name
        FROM sys.objects o
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        WHERE s.name = @schema AND o.name = @table AND o.type IN ('U', 'V');

        SELECT @schema_name AS schema_name, @table_name AS table_name, @type AS type WHERE @id IS NOT NULL;

        SELECT c.name, t.name AS type_name, c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity, c.is_computed
        FROM sys.columns c
        JOIN sys.types t ON t.user_type_id = c.user_type_id
        WHERE c.object_id = @id
        ORDER BY c.column_id;

        SELECT i.name, i.type_desc, i.is_unique, i.is_primary_key, c.name AS column_name, ic.is_included_column
        FROM sys.indexes i
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE i.object_id = @id AND i.type > 0
        ORDER BY i.index_id, ic.is_included_column, ic.key_ordinal, ic.index_column_id;

        SELECT fk.name, pc.name AS column_name, rs.name AS referenced_schema, rt.name AS referenced_table, rc.name AS referenced_column
        FROM sys.foreign_keys fk
        JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
        JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
        JOIN sys.tables rt ON rt.object_id = fkc.referenced_object_id
        JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
        JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
        WHERE fk.parent_object_id = @id
        ORDER BY fk.name, fkc.constraint_column_id;
        """;

    private readonly SafetyOptions _options = options.Value;

    #region List

    public async Task<SchemaList> ListSchemasAsync(AuditScope audit, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await connections.OpenAsync(cancellationToken);
            await using var command = CreateCommand(connection, SchemasSql);
            AddAllowedSchemas(command);

            var schemas = new List<SchemaInfo>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                schemas.Add(new SchemaInfo(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
            }

            audit.RowCount = schemas.Count;
            return new SchemaList(schemas);
        }
        catch (SqlException exception)
        {
            throw Failed(audit, exception);
        }
    }

    public async Task<TableList> ListTablesAsync(AuditScope audit, string? schema, int offset, int? pageSize, CancellationToken cancellationToken)
    {
        if (offset < 0 || pageSize < 1)
        {
            throw audit.Reject(RejectionReason.InvalidArgument, "offset must be 0 or more and pageSize must be 1 or more.");
        }

        schema = string.IsNullOrWhiteSpace(schema) ? null : schema;
        if (schema is not null && !policy.IsSchemaAllowed(schema))
        {
            throw audit.Reject(RejectionReason.SchemaNotAllowed, $"Schema '{schema}' is not in the list of allowed schemas.");
        }

        var take = Math.Min(pageSize ?? _options.DefaultPageSize, _options.MaxPageSize);

        try
        {
            await using var connection = await connections.OpenAsync(cancellationToken);
            await using var command = CreateCommand(connection, TablesSql);
            AddAllowedSchemas(command);
            command.Parameters.Add(new SqlParameter("@schema", SqlDbType.NVarChar, 128) { Value = (object?)schema ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@offset", SqlDbType.Int) { Value = offset });
            command.Parameters.Add(new SqlParameter("@take", SqlDbType.Int) { Value = take + 1 });

            var tables = new List<TableInfo>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var isTable = reader.GetString(2).Trim() == "U";
                tables.Add(new TableInfo(
                    reader.GetString(0),
                    reader.GetString(1),
                    isTable ? "table" : "view",
                    isTable && !reader.IsDBNull(3) ? reader.GetInt64(3) : null));
            }

            var hasMore = tables.Count > take;
            if (hasMore)
            {
                tables.RemoveAt(tables.Count - 1);
            }

            audit.RowCount = tables.Count;
            return new TableList(tables, offset, hasMore ? offset + tables.Count : null);
        }
        catch (SqlException exception)
        {
            throw Failed(audit, exception);
        }
    }

    #endregion

    #region Describe

    public async Task<TableDescription> DescribeTableAsync(AuditScope audit, string? schema, string? table, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(schema) || string.IsNullOrWhiteSpace(table))
        {
            throw audit.Reject(RejectionReason.InvalidArgument, "schema and table are required.");
        }

        if (!policy.IsSchemaAllowed(schema))
        {
            throw audit.Reject(RejectionReason.SchemaNotAllowed, $"Schema '{schema}' is not in the list of allowed schemas.");
        }

        try
        {
            await using var connection = await connections.OpenAsync(cancellationToken);
            await using var command = CreateCommand(connection, DescribeSql);
            command.Parameters.Add(new SqlParameter("@schema", SqlDbType.NVarChar, 128) { Value = schema });
            command.Parameters.Add(new SqlParameter("@table", SqlDbType.NVarChar, 128) { Value = table });

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw audit.Reject(RejectionReason.TableNotFound, $"Table or view '{schema}.{table}' was not found.");
            }

            var schemaName = reader.GetString(0);
            var tableName = reader.GetString(1);
            var kind = reader.GetString(2).Trim() == "U" ? "table" : "view";

            await reader.NextResultAsync(cancellationToken);
            var columns = await ReadColumnsAsync(reader, cancellationToken);

            await reader.NextResultAsync(cancellationToken);
            var indexes = await ReadIndexesAsync(reader, cancellationToken);

            await reader.NextResultAsync(cancellationToken);
            var foreignKeys = await ReadForeignKeysAsync(reader, cancellationToken);

            var denied = policy.DeniedColumnsOf(schemaName, tableName);
            var primaryKey = indexes.FirstOrDefault(index => index.PrimaryKey)?.Columns ?? [];
            var described = columns
                .Select(column => column with { PrimaryKey = primaryKey.Contains(column.Name), Masked = denied.Contains(column.Name) })
                .ToList();

            audit.RowCount = described.Count;
            return new TableDescription(schemaName, tableName, kind, described, indexes, foreignKeys);
        }
        catch (SqlException exception)
        {
            throw Failed(audit, exception);
        }
    }

    private static async Task<List<ColumnInfo>> ReadColumnsAsync(SqlDataReader reader, CancellationToken cancellationToken)
    {
        var columns = new List<ColumnInfo>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var type = FormatType(reader.GetString(1), reader.GetInt16(2), reader.GetByte(3), reader.GetByte(4));
            columns.Add(new ColumnInfo(reader.GetString(0), type, reader.GetBoolean(5), reader.GetBoolean(6), reader.GetBoolean(7), false, false));
        }

        return columns;
    }

    private static async Task<List<IndexInfo>> ReadIndexesAsync(SqlDataReader reader, CancellationToken cancellationToken)
    {
        var indexes = new List<(string Name, string Kind, bool Unique, bool PrimaryKey, List<string> Columns, List<string> Included)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var name = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (indexes.Count == 0 || indexes[^1].Name != name)
            {
                indexes.Add((name, reader.GetString(1).ToLowerInvariant(), reader.GetBoolean(2), reader.GetBoolean(3), [], []));
            }

            (reader.GetBoolean(5) ? indexes[^1].Included : indexes[^1].Columns).Add(reader.GetString(4));
        }

        return indexes.Select(index => new IndexInfo(index.Name, index.Kind, index.Unique, index.PrimaryKey, index.Columns, index.Included)).ToList();
    }

    private async Task<List<ForeignKeyInfo>> ReadForeignKeysAsync(SqlDataReader reader, CancellationToken cancellationToken)
    {
        var keys = new List<(string Name, string Table, List<string> Columns, List<string> Referenced)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!policy.IsSchemaAllowed(reader.GetString(2)))
            {
                continue;
            }

            var name = reader.GetString(0);
            if (keys.Count == 0 || keys[^1].Name != name)
            {
                keys.Add((name, $"{reader.GetString(2)}.{reader.GetString(3)}", [], []));
            }

            keys[^1].Columns.Add(reader.GetString(1));
            keys[^1].Referenced.Add(reader.GetString(4));
        }

        return keys.Select(key => new ForeignKeyInfo(key.Name, key.Columns, key.Table, key.Referenced)).ToList();
    }

    internal static string FormatType(string name, short maxLength, byte precision, byte scale) => name switch
    {
        "nvarchar" or "nchar" => $"{name}({(maxLength == -1 ? "max" : (maxLength / 2).ToString(CultureInfo.InvariantCulture))})",
        "varchar" or "char" or "varbinary" or "binary" => $"{name}({(maxLength == -1 ? "max" : maxLength.ToString(CultureInfo.InvariantCulture))})",
        "decimal" or "numeric" => $"{name}({precision},{scale})",
        "datetime2" or "datetimeoffset" or "time" => $"{name}({scale})",
        _ => name,
    };

    #endregion

    private SqlCommand CreateCommand(SqlConnection connection, string text) =>
        new(text, connection) { CommandType = CommandType.Text, CommandTimeout = _options.CommandTimeoutSeconds };

    private void AddAllowedSchemas(SqlCommand command) =>
        command.Parameters.Add(new SqlParameter("@schemas", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(policy.AllowedSchemas) });

    private ToolCallException Failed(AuditScope audit, SqlException exception)
    {
        var (reason, message) = SqlErrorMapper.Map(exception, _options.CommandTimeoutSeconds);
        LogSqlError(logger, exception.Number, exception.Class, exception.State, reason.ToCode());
        return audit.Error(reason, message);
    }

    [LoggerMessage(EventId = 2100, Level = LogLevel.Warning, Message = "SQL Server error {Number} (class {Class}, state {State}) reported to the client as {Reason}")]
    private static partial void LogSqlError(ILogger logger, int number, byte @class, byte state, string reason);
}
