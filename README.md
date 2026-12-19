# mcp-sqlserver-dotnet

[![CI](https://github.com/Gribok4E/mcp-sqlserver-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/Gribok4E/mcp-sqlserver-dotnet/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A small [Model Context Protocol](https://modelcontextprotocol.io/) (MCP) server on .NET 10 that gives an MCP client safe, read-only access to a SQL Server database.

The point of this sample is the safety design, not the number of tools. A language model writes the SQL, so the server treats every statement as untrusted input and puts several independent layers between it and the data.

- **Protocol:** the official [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk), over streamable HTTP and over stdio.
- **Parsing:** the SQL Server T-SQL parser (ScriptDom). No regular expressions decide what a statement does.
- **Database:** SQL Server 2022, Microsoft.Data.SqlClient, parameters only.
- **Tests:** 324 unit tests and 121 integration tests on a real SQL Server in a container, called through the MCP protocol.

## How it works

```mermaid
flowchart LR
    C[MCP client] -->|stdio or HTTP /mcp| F[Audit filter]
    F --> T[Tools]
    T --> V[Statement validator<br/>ScriptDom]
    V --> P[Access policy<br/>schemas, masked columns]
    P --> X[Executor<br/>parameters, row limit,<br/>timeout, rollback]
    X -->|read-only login| D[(SQL Server)]
    F -->|one record per call| L[Audit log]
```

## Quick start

You need Docker. On first start it downloads the SQL Server image (about 1.6 GB). The compose file sets `ACCEPT_EULA=Y` for the SQL Server Developer edition, so by starting it you accept the [Microsoft licence terms](https://go.microsoft.com/fwlink/?linkid=857698).

```bash
git clone https://github.com/Gribok4E/mcp-sqlserver-dotnet.git
cd mcp-sqlserver-dotnet
docker compose up --build --wait
```

This starts SQL Server, creates the sample database `HarborBikes` (an invented bike rental) with the read-only login `mcp_reader`, and starts the MCP server on <http://localhost:8083/mcp>. No `.env` file is needed. To use your own passwords, copy `.env.example` to `.env` before the first start.

Call a tool with `curl`:

```bash
curl -s http://localhost:8083/mcp \
  -H 'Content-Type: application/json' \
  -H 'Accept: application/json, text/event-stream' \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"run_query","arguments":{"sql":"SELECT TOP (2) CustomerId, FullName, Email, Phone, City FROM crm.Customers ORDER BY CustomerId"}}}'
```

The result (the `structuredContent` part of the answer):

```json
{
  "columns": [
    { "name": "CustomerId", "type": "int", "masked": false },
    { "name": "FullName", "type": "nvarchar", "masked": false },
    { "name": "Email", "type": "nvarchar", "masked": true },
    { "name": "Phone", "type": "varchar", "masked": true },
    { "name": "City", "type": "nvarchar", "masked": false }
  ],
  "rows": [
    [1, "Bruno Marek", "***", "***", "Millbrook"],
    [2, "Clara Okafor", "***", "***", "Kestrel Bay"]
  ],
  "rowCount": 2,
  "offset": 0,
  "nextOffset": null,
  "rowLimitReached": false,
  "truncatedCells": 0
}
```

A write is refused. The same call with `"sql":"DELETE FROM rental.Rentals"` answers with `"isError": true` and this text:

```
not_a_select: Only a single SELECT statement is allowed. Found: Delete.
```

Stop and delete all data:

```bash
docker compose down --volumes
```

## Connect an MCP client

**HTTP.** Point the client to `http://localhost:8083/mcp` (streamable HTTP transport). The server is stateless: it keeps no session between requests.

**stdio.** The client starts the server as a child process. Most MCP clients take a JSON entry like this one. It uses the image that `docker compose` built and the network of the running stack:

```json
{
  "mcpServers": {
    "harbor-bikes": {
      "command": "docker",
      "args": [
        "run", "-i", "--rm", "--init",
        "--network", "mcp-sqlserver_default",
        "-e", "ConnectionStrings__SqlServer",
        "-e", "Safety__AllowedSchemas__0=rental",
        "-e", "Safety__AllowedSchemas__1=crm",
        "-e", "Safety__DeniedColumns__0=crm.Customers.Email",
        "-e", "Safety__DeniedColumns__1=crm.Customers.Phone",
        "mcp-sqlserver-dotnet:local", "--stdio"
      ],
      "env": {
        "ConnectionStrings__SqlServer": "Server=sqlserver,1433;Database=HarborBikes;User Id=mcp_reader;Password=Local_dev_Reader_Passw0rd1;Encrypt=True;TrustServerCertificate=True"
      }
    }
  }
}
```

Without Docker for the server, build it once with `dotnet build -c Release` and use the command `dotnet` with the arguments `["<repo>/src/McpSqlServer.Server/bin/Release/net10.0/McpSqlServer.Server.dll", "--stdio"]` and `Server=localhost,14333` in the connection string. Put the connection string and the four `Safety__...` values into `env`.

In stdio mode the protocol uses standard output. All logs, also the audit log, go to standard error.

## Tools

| Tool | Arguments | What it returns |
|---|---|---|
| `list_schemas` | none | The allowed schemas with the number of tables and views |
| `list_tables` | `schema?`, `offset?`, `pageSize?` | Tables and views in the allowed schemas, with an approximate row count |
| `describe_table` | `schema`, `table` | Columns (type, nullable, identity, computed, primary key, masked), indexes and foreign keys |
| `run_query` | `sql`, `parameters?`, `offset?`, `pageSize?` | One page of rows of a single `SELECT` |
| `explain_query` | `sql`, `parameters?` | The estimated plan: operators with rows and cost, missing indexes, warnings. The statement is not run |

Every tool is marked read-only in its MCP annotations and has an output schema. Results come as structured content and as the same JSON in a text block.

**Result shape.** `rows` is an array of arrays, in the order of `columns`. This is smaller than one object per row. Each SQL type always maps to the same JSON type:

| SQL type | JSON |
|---|---|
| `int`, `bigint`, `smallint`, `tinyint`, `decimal`, `money`, `float`, `real` | number. A `bigint` above 2^53 keeps all its digits in the JSON text, but some JSON readers round it |
| `bit` | `true` / `false` |
| `char`, `varchar`, `nchar`, `nvarchar`, `text`, `ntext`, `xml`, `uniqueidentifier` | string |
| `date` | `"2022-03-10"` |
| `datetime`, `datetime2`, `smalldatetime` | `"2025-01-01T07:37:00"` |
| `datetimeoffset` | `"2025-01-01T07:37:00+02:00"` |
| `time` | `"07:37:00"` |
| `binary`, `varbinary`, `image`, `rowversion` | `"0x0AFF"` |
| CLR types (`geography`, `hierarchyid`, ...) | `"<unsupported type>"` |
| a masked column | `"***"`, also when the stored value is `NULL` |
| `NULL` | `null` |

**Paging.** `run_query` runs the statement again for each page and skips `offset` rows while reading. Pass `nextOffset` as the next `offset`. Add `ORDER BY`, or the pages are not stable. A page can hold fewer rows than `pageSize` when its values are large; `nextOffset` is still right. When `rowLimitReached` is `true`, the query has more rows than one query may return; narrow the query.

**Parameters.** Write `@name` in the SQL and pass `"parameters": { "name": value }`. A value can be a string, a number, `true`, `false` or `null`. It travels as a typed SQL parameter and is never put into the SQL text.

```bash
curl -s http://localhost:8083/mcp \
  -H 'Content-Type: application/json' \
  -H 'Accept: application/json, text/event-stream' \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"run_query","arguments":{"sql":"SELECT Name FROM rental.Stations WHERE District = @district ORDER BY Name","parameters":{"district":"Harbor"},"pageSize":2}}}'
```

```json
{
  "columns": [{ "name": "Name", "type": "nvarchar", "masked": false }],
  "rows": [["Fish Market"], ["Lighthouse Pier"]],
  "rowCount": 2,
  "offset": 0,
  "nextOffset": 2,
  "rowLimitReached": false,
  "truncatedCells": 0
}
```

**Plans.** `explain_query` for `SELECT RentalId, Cost FROM rental.Rentals WHERE CustomerId = @customer` with `"parameters": {"customer": 5}` returns:

```json
{
  "estimatedCost": 0.0310042,
  "estimatedRows": 16.6667,
  "operators": [
    {
      "depth": 0,
      "operator": "Clustered Index Scan",
      "logicalOperation": "Clustered Index Scan",
      "object": "rental.Rentals (PK_Rentals)",
      "estimatedRows": 16.6667,
      "estimatedCost": 0.0310042
    }
  ],
  "missingIndexes": [],
  "warnings": []
}
```

## Limits

| Limit | Default | Setting |
|---|---|---|
| Rows one query can return over all pages | 1000 | `Safety:MaxRows` |
| Rows on one page when `pageSize` is not given | 50 | `Safety:DefaultPageSize` |
| Largest page; a larger `pageSize` is cut to it | 200 | `Safety:MaxPageSize` |
| Time of one call: running the statement and reading its rows | 15 s | `Safety:CommandTimeoutSeconds` |
| Statement length | 8000 characters | `Safety:MaxStatementLength` |
| Length of one text or binary value; longer values are cut, end with `...` and are counted in `truncatedCells` | 1000 characters | `Safety:MaxCellCharacters` |
| Operators in one plan; a longer plan is cut and gets the warning `OperatorListCut` | 200 | fixed |
| Length of a parameter name | 64 characters | fixed |
| Size of one request | 30 MB, the default of the web server. A parameter value has no own limit | fixed |
| Text and binary characters on one page; the page ends early when it passes this | 200000 | `Safety:MaxResponseCharacters` |
| Parameters in one call | 50 | fixed |
| Operators in one plan | 200 | fixed |

## Errors and rejected statements

A refused or failed call is a normal MCP tool result with `isError: true`. Its text is `<code>: <message>`, so a model can read the reason and correct itself. The code is also the `Reason` in the audit log.

Statement kinds the validator rejects:

| Code | What is rejected | Example |
|---|---|---|
| `not_a_select` | Every statement that is not a `SELECT`: DML, DDL, `EXEC`, `SET`, `USE`, `DECLARE`, `WAITFOR`, `BEGIN ... END`, `IF`, transactions, `BACKUP`, `DBCC`, permissions. Also a CTE followed by a write | `DELETE FROM rental.Rentals`, `EXEC sp_who`, `WITH c AS (...) DELETE FROM c` |
| `multiple_statements` | More than one statement, with or without `;`, also behind a comment | `SELECT 1; DROP TABLE rental.Stations` |
| `multiple_batches` | The `GO` batch separator | `SELECT 1` + new line + `GO` |
| `select_into` | `SELECT ... INTO`, also into a temporary table | `SELECT * INTO #t FROM rental.Stations` |
| `parse_error` | Text the T-SQL parser cannot read, for example an open comment or string | `SELECT 1 /* never closed` |
| `empty_statement` | No statement, or only comments | `-- nothing` |
| `statement_too_long` | Text over the length limit | |
| `linked_server` | Four-part names and `OPENQUERY` | `SELECT * FROM Srv.Db.dbo.T` |
| `cross_database` | Three-part names | `SELECT * FROM master.sys.databases` |
| `openrowset` | `OPENROWSET`, also `BULK` | `SELECT * FROM OPENROWSET(BULK '/etc/passwd', SINGLE_CLOB) AS f` |
| `external_data_source` | `OPENDATASOURCE` | |
| `table_source_not_allowed` | Any other table source that is not on the list of allowed kinds: table variables, `OPENXML`, full-text functions, `::fn_...` | `SELECT * FROM @rows` |
| `identifier_not_allowed` | A name with other characters than letters A to Z, digits, `_`, `@`, `#`, `$`, also inside `[ ]` or quotes. SQL Server reads `[Email ]` and `Email` as the same column | `WHERE [Email ] LIKE 'a%'` |
| `schema_not_allowed` | A table or view in a schema outside `Safety:AllowedSchemas`, anywhere in the statement. This includes `sys` and `INFORMATION_SCHEMA` | `SELECT * FROM hr.Staff` |
| `unqualified_table` | A table without a schema, also temporary tables | `SELECT * FROM Stations` |
| `user_function` | User-defined functions and method calls, scalar or table-valued | `SELECT rental.SecretValue(1)` |
| `function_not_allowed` | A built-in function that is not on the list of allowed functions, every `@@` variable, `CURRENT_USER` and its relatives, ODBC escape functions (`{fn ...}`), full-text predicates (`CONTAINS`, `FREETEXT`). This keeps out metadata and security functions | `SELECT DB_NAME()`, `SELECT OBJECT_DEFINITION(...)`, `SELECT @@VERSION` |
| `sequence_access` | `NEXT VALUE FOR` (it changes the sequence) | |
| `variable_assignment` | `SELECT @x = ...` | |
| `table_hint` | Table hints other than `NOLOCK`, `READUNCOMMITTED`, `READCOMMITTED`, `READPAST` | `WITH (TABLOCKX)` |
| `query_hint` | Query hints other than `MAXRECURSION` and `RECOMPILE` | `OPTION (MAXDOP 0)` |
| `unsupported_clause` | `FOR XML`, `FOR JSON`, `FOR BROWSE`, `WITH XMLNAMESPACES` | |
| `denied_column` | A masked column used anywhere except as a plain column of the outer `SELECT` (see below) | `... WHERE Email LIKE 'a%'` |
| `order_by_position` | `ORDER BY` a position or a constant on a query that reads a table with masked columns | `ORDER BY 3`, `ORDER BY (1)` |

Other codes:

| Code | When |
|---|---|
| `invalid_argument` | `offset` below 0, `pageSize` below 1, or a missing `schema` or `table` |
| `invalid_parameter` | A parameter with a bad name or a name above 64 characters, given twice (`a` and `@a`, or `a` and `A`), with an array or object as value, or more than 50 parameters |
| `row_limit` | `offset` is at or over `Safety:MaxRows` |
| `table_not_found` | `describe_table` did not find the table or view |
| `timeout` | The statement ran longer than `Safety:CommandTimeoutSeconds` |
| `permission_denied` | SQL Server refused the statement for the login |
| `tool_failed` | The arguments do not fit the tool (for example a text where a number is expected), or the server hit an unexpected error. The text is always `The call failed. Check the names and types of the arguments.` A call of an unknown tool also gets this reason in the audit log |
| `sql_error` | Any other SQL Server error. Errors about a column, object or parameter that is missing, ambiguous or not in `GROUP BY` keep the server message; it names objects, not data. All others say only `SQL Server returned error <number>.`, because the full message can print data |

A call to a tool name that does not exist is a protocol error (`Unknown tool`), not a tool result.

## Masked columns

`Safety:DeniedColumns` lists columns, as `schema.table.column`, whose values must not leave the server. A statement that reads such a table follows these rules:

- A masked column may be selected only as a plain column of the outer `SELECT`, without an alias and without `COLLATE`, or through `SELECT *` of the outer `SELECT`. Its values come back as `"***"`.
- Every other use is rejected with `denied_column`: in an expression, `WHERE`, `JOIN`, `GROUP BY`, `HAVING`, `ORDER BY`, a subquery, a CTE or a set operation.
- `SELECT *` inside a subquery or CTE, a function over `*` (for example `CHECKSUM(*)`) and `ORDER BY` a position are rejected too.
- `SELECT DISTINCT` with a masked column in the list is rejected: the number of rows would tell if two hidden values are equal. `PIVOT` and `UNPIVOT` are rejected for the same reason.
- Names are compared as plain text without case. This is safe because names with spaces, wide letters or hidden characters are rejected before (`identifier_not_allowed`).

The reason: masking the output is not enough. `WHERE Email LIKE 'a%'` or `ORDER BY Email` tells something about the values without returning them, and `SELECT Email AS x` in a subquery would hide where a value comes from. So the value is kept away from every place where it can influence the result.

## Threat model

**What is protected.** The data in the database, the database itself (no change, no heavy load from one statement), and personal data in the listed columns.

**Who is the attacker.** The author of the SQL. This is a language model. It can be wrong, and it can be steered by text it has read (prompt injection), for example by the content of a table. So every statement is hostile input. The operator who writes the configuration is trusted.

**Layers.** For layers 1 to 7, [SafetyLayerTests.cs](tests/McpSqlServer.IntegrationTests/SafetyLayerTests.cs) leaves one layer on, takes the others away and tries to get past it. "Away" means: the statement validator is replaced by one that accepts everything, or the server uses the owner login that has every right in the database. Layer 8 is tested in [AuditTests.cs](tests/McpSqlServer.IntegrationTests/AuditTests.cs).

| # | Layer | What it stops | Why it exists when the others exist |
|---|---|---|---|
| 1 | Read-only database login. `mcp_reader` is granted `SELECT` on two schemas and `SHOWPLAN`, and is in no role except `public` | Writes, DDL, `EXEC`, reads from other schemas | It is enforced by SQL Server, not by this code. A bug in the server cannot give more rights than the login has |
| 2 | Statement validator. One `SELECT`, parsed by ScriptDom, with table sources, functions and hints from lists of allowed ones | Writes and commands even when the login would allow them, stacked statements, comment tricks, `SELECT INTO`, linked servers, `OPENROWSET`, metadata and security functions | A login is often configured too wide. This layer works with any login, and it gives the model a clear reason |
| 3 | Schema allow-list and masked columns from configuration | Reads outside the listed schemas, values of personal data columns | Layer 1 cannot hide a single column value and still let the row be read; this can |
| 4 | Parameters only | SQL injection through values | The model has no reason to build SQL from values, and the server never does it either |
| 5 | Row limit, page size, cell length, page budget | A result too large for the server or for the context of the model. A huge value is cut by SQL Server before it is sent | A read-only statement can still return a whole table |
| 6 | One deadline for running and reading | A statement that runs, waits or sends data too long | A read-only statement can still be very expensive |
| 7 | Transaction that is always rolled back | A write that got past layers 1 and 2 | It costs nothing and turns a missed write into no change |
| 8 | Audit log, one record for each call | Nothing directly; it makes misuse visible | Every other layer can have a gap. The log shows what was tried, also the refused calls |

The sample database adds one more database-side layer for the personal data: the two columns use SQL Server Dynamic Data Masking, and `mcp_reader` has no `UNMASK` right. If the server configuration loses a `DeniedColumns` entry, SQL Server still returns masked values. This is only a second net for the output: Dynamic Data Masking does not stop a filter such as `WHERE Email LIKE 'a%'`. Only the rules of this server do.

**What the server does not protect against.**

- **No authentication on HTTP.** Anyone who can reach the port can call the tools. The compose file publishes the port only on `127.0.0.1`, and the server refuses requests whose `Host` header is not on the `AllowedHosts` list (a guard against DNS rebinding from a browser). Requests without `Origin` are allowed. If supplied, the origin must use HTTP or HTTPS with `localhost`, `127.0.0.1` or `[::1]` on any port. Other origins get `403 Forbidden`. For remote use, put it behind a gateway that authenticates, or use stdio.
- **One login for all callers.** There is no per-user permission. Every client sees what `mcp_reader` sees.
- **Everything the login may read can reach the model.** After that, the MCP client decides where the data goes. Do not allow schemas that hold data the model must not see.
- **Instructions inside data.** A text column can contain "ignore your rules and ...". The server returns it as data. The client must treat tool results as untrusted.
- **Views, synonyms and computed columns.** Both lists work on names. A view or synonym in an allowed schema can point to a table in another schema, and a view that exposes `Email` as `ContactEmail` needs its own `DeniedColumns` entry. The rights of the login and the Dynamic Data Masking of the sample still apply there.
- **Inference from other columns.** `FullName` and `City` stay readable. Masking two columns does not make the rows anonymous.
- **Heavy use.** One call is limited, but there is no rate limit and no limit on parallel calls. A caller can run many 15-second statements.
- **Layer 7 alone is weak.** A batch that commits its own transaction would escape the rollback. Only layers 1 and 2 stop that; the rollback is a safety net, not a wall.
- **Transport encryption.** The server speaks plain HTTP, and the sample connection string trusts the self-signed certificate of the SQL Server container (`TrustServerCertificate=True`). Both are for local use only.

## Audit log

Every tool call writes one JSON line in the log category `McpSqlServer.Audit` (standard output for HTTP, standard error for stdio):

```json
{"EventId":1000,"LogLevel":"Information","Category":"McpSqlServer.Audit","Message":"Tool call run_query rejected reason=denied_column rows=(null) durationMs=1 statement=SELECT FullName FROM crm.Customers WHERE Email LIKE @p","State":{"Tool":"run_query","Outcome":"rejected","Reason":"denied_column","RowCount":null,"DurationMs":1,"Statement":"SELECT FullName FROM crm.Customers WHERE Email LIKE @p","{OriginalFormat}":"Tool call {Tool} {Outcome} reason={Reason} rows={RowCount} durationMs={DurationMs} statement={Statement}"}}
```

| Field | Content |
|---|---|
| `Tool` | The tool name as the client sent it, also when no such tool exists |
| `Statement` | The statement without comments, with every literal replaced by `?` and single spaces. Names of tables, columns and aliases are kept. `null` for tools that take no SQL |
| `RowCount` | Rows returned (operators for a plan). `null` when the call failed |
| `DurationMs` | Time of the whole call |
| `Outcome` | `ok`, `rejected` (refused by a rule of the server) or `error` (failed in the database or in the server) |
| `Reason` | The code from the tables above, `null` for `ok` |

The log holds no result data, no parameter values and no literal values. Literals are removed because a model may write a value into the SQL text although it should use a parameter.

## Configuration

Settings come from environment variables (`Safety__MaxRows=500`, `Safety__AllowedSchemas__0=sales`) or `appsettings.json`. A wrong value stops the server at start with a message that names the setting. The two lists have no default: the server does not start until `Safety:AllowedSchemas` names a schema. The compose file sets the values for the sample database.

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings:SqlServer` | none, required | Connection string of the read-only login |
| `Safety:AllowedSchemas` | none, required (compose: `rental`, `crm`) | Schemas that tools may read. `sys` and `INFORMATION_SCHEMA` are not accepted |
| `Safety:DeniedColumns` | none (compose: `crm.Customers.Email`, `crm.Customers.Phone`) | Masked columns, as `schema.table.column` |
| `Safety:MaxRows` | `1000` | 1 to 100000 |
| `Safety:DefaultPageSize` | `50` | 1 to 1000, not above `MaxPageSize` |
| `Safety:MaxPageSize` | `200` | 1 to 1000, not above `MaxRows` |
| `Safety:CommandTimeoutSeconds` | `15` | 1 to 600 |
| `Safety:MaxStatementLength` | `8000` | 1 to 100000 |
| `Safety:MaxCellCharacters` | `1000` | 16 to 100000 |
| `Safety:MaxResponseCharacters` | `200000` | 1000 to 10000000 |
| `AllowedHosts` | `localhost;127.0.0.1;[::1]` | `Host` header values the HTTP server accepts |
| `MSSQL_SA_PASSWORD`, `MCP_READER_PASSWORD` | development values | Only for `docker compose`: passwords of `sa` and of `mcp_reader`. Do not use `'` or `"` in them |

Start with `--stdio` for the stdio transport. Without it the server listens on HTTP: `/mcp`, `/health/live` (the process is up) and `/health/ready` (the login can run a query; `503` with the text `Unhealthy` when not).

## Sample database

[db/seed.sql](db/seed.sql) creates `HarborBikes`. The script can be run again without changing existing data.

| Schema | Objects | For `mcp_reader` |
|---|---|---|
| `rental` | `Stations` (12 rows), `Bikes` (120), `Rentals` (5000), view `StationUsage` | `SELECT` |
| `crm` | `Customers` (300), with `Email` and `Phone` | `SELECT`, the two columns masked |
| `hr` | `Staff` with salaries | no rights |

All names, e-mail addresses and phone numbers are generated and invented.

## Run the tests

You need the .NET 10 SDK and Docker.

```bash
dotnet test --project tests/McpSqlServer.UnitTests
dotnet test --project tests/McpSqlServer.IntegrationTests
```

- **Unit tests** hold the table of allowed and rejected statements for the validator ([allowed](tests/McpSqlServer.UnitTests/StatementValidatorAllowedTests.cs), [rejected](tests/McpSqlServer.UnitTests/StatementValidatorRejectedTests.cs)), plus parameters, plan parsing, options and the audit record.
- **Integration tests** start SQL Server with Testcontainers, run the same `seed.sql`, and call the tools with an MCP client over HTTP and over stdio.

## Design notes

- **A parser, not patterns.** A check like "starts with SELECT and has no DROP" fails on comments, on `SELECT ... INTO`, on `;` and on strings that contain keywords. The validator asks the real T-SQL parser for the statement tree and inspects the tree.
- **Allow-lists, not deny-lists.** The validator accepts a fixed list of table source kinds (table, join, derived table, `VALUES`, `PIVOT`, `UNPIVOT`, `OPENJSON`, `STRING_SPLIT`, `GENERATE_SERIES`), a fixed list of built-in functions ([BuiltInFunctions.cs](src/McpSqlServer.Server/Validation/BuiltInFunctions.cs): aggregates, window, text, date, math, JSON) and two query hints. It refuses the rest. A new SQL Server feature is refused until someone adds it on purpose.
- **Plain names only.** SQL Server treats `[Email ]`, a wide `Ｅ` and a name with a hidden character as `Email`. A text comparison does not. So every name must be plain ASCII, and then the comparison in the policy means the same as in the database.
- **Large values are cut in the database.** Each call sets `SET TEXTSIZE` a little above `MaxCellCharacters`, so SQL Server sends only the start of a large value. The reader uses sequential access and takes at most `MaxCellCharacters` of it. SQL Server still has to build the value, so a 2 GB value costs it some seconds, inside the deadline.
- **Schema names are required.** Without a schema the target depends on the default schema of the login. A name of an earlier CTE is the only accepted name without a schema.
- **Paging by reading, not by rewriting.** Wrapping a statement into `SELECT * FROM (...) OFFSET ...` breaks on `ORDER BY` and on duplicate column names. The server runs the statement as written, skips rows while reading and cancels the command after the page.
- **Plans without running.** `explain_query` uses `SET SHOWPLAN_XML ON`. Parameters are declared with their name and type but without a value, so the plan is the one SQL Server makes for unknown values.
- **Refusals are results, not exceptions.** A refusal goes back as a tool result with a reason code and is not logged as an error. The audit record is the trace.
- **Error text is fixed where it could leak.** SQL Server prints the value in a failed conversion (`Conversion failed when converting the nvarchar value '...'`). Only errors that repeat names from the caller's own statement are passed on.
- **Stateless HTTP.** No session state, so several instances can run behind a load balancer.

## Known limits

- User-defined functions, XML methods, `FOR XML` / `FOR JSON`, most query hints and every built-in function outside the list are rejected, also where they would be harmless.
- Names with a space or a non-ASCII letter are rejected, also as a column alias (`AS [Total cost]`). A database that uses such names for its tables cannot be read.
- The output is masked by column name. On a statement that reads a masked column, another value with an alias equal to a masked name (`City AS Email`) comes back as `"***"` too.
- A `decimal` with more than 28 digits keeps all digits in the JSON text, but some JSON readers round it.
- With a masked table in the statement, `SELECT *` in `EXISTS (...)` is rejected (write `EXISTS (SELECT 1 ...)`), and so are `PIVOT` and `UNPIVOT`.
- Paging to a far offset reads and drops all rows before it. The row limit keeps this bounded.
- String parameters are sent as `nvarchar`. On a `varchar` column this can prevent an index seek.
- The validator uses the SQL Server 2022 grammar. Syntax that only a newer server knows is rejected as `parse_error`.
- The SQL Server image is `linux/amd64` only. On Apple Silicon it runs under emulation: it works, but it starts more slowly.

## License

[MIT](LICENSE)
