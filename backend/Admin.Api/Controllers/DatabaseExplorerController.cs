using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #441: the live database structure (schemas, tables, columns, keys, indexes, sizes, grants) read from pg_catalog,
/// and a read-only preview of a table's first rows. No free-text SQL: a previewed table must be one the catalog listed,
/// and every identifier in the preview comes from the catalog, never from the request.
/// </summary>
[ApiController]
[Route("api/database")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class DatabaseExplorerController(IServiceProvider services) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Structure([FromQuery] string? db, CancellationToken ct)
    {
        var (context, error) = await OpenAsync(db, ct);
        if (error is not null) return error;
        await using var _ = context!.Owned;
        var (tables, connectedAs) = await DatabaseCatalog.RunReadOnlyAsync(context.Db,
            async conn => (await DatabaseCatalog.ReadAsync(conn, ct), await DatabaseCatalog.ConnectedAsAsync(conn, ct)), ct);
        return Ok(new { db = context.Name, demoConfigured = services.GetService<DemoDatabase>() is not null, connectedAs, tables });
    }

    [HttpGet("rows")]
    public async Task<IActionResult> Rows([FromQuery] string? db, [FromQuery] string? schema, [FromQuery] string? table, CancellationToken ct)
    {
        var (context, error) = await OpenAsync(db, ct);
        if (error is not null) return error;
        await using var _ = context!.Owned;
        DbPreview? preview;
        try
        {
            preview = await DatabaseCatalog.RunReadOnlyAsync(context.Db, async conn =>
            {
                var found = DatabaseCatalog.Find(await DatabaseCatalog.ReadAsync(conn, ct), schema, table);
                return found is null ? null : await DatabaseCatalog.PreviewAsync(conn, found, ct);
            }, ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return Conflict(new { error = "The admin console's database role can't read this table." });
        }
        if (preview is null) return NotFound(new { error = "No such table." });

        // Audited in the live database whichever one was read, like every other admin action.
        var live = services.GetRequiredService<SamSyncDbContext>();
        live.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null,
            SourceApp = "admin",
            Action = "DatabaseRowsPreviewed",
            EntitySchema = preview.Schema,
            EntityTable = preview.Table,
            DiffJson = JsonSerializer.Serialize(new { db = context.Name, rows = preview.Rows.Count }),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await live.SaveChangesAsync(ct);
        return Ok(preview);
    }

    private sealed record Target(string Name, SamSyncDbContext Db, IAsyncDisposable? Owned);

    private async Task<(Target?, IActionResult?)> OpenAsync(string? db, CancellationToken ct)
    {
        var name = string.IsNullOrWhiteSpace(db) ? DataModes.Live : db.Trim().ToLowerInvariant();
        if (!DataModes.IsKnown(name)) return (null, BadRequest(new { error = "db must be 'live' or 'demo'." }));
        if (name == DataModes.Live && await LiveDataOnlyAttribute.IsLockedAsync(services, ct)) return (null, LiveDataOnlyAttribute.Refused());
        var live = services.GetService<SamSyncDbContext>();
        if (live is null || !live.Database.IsNpgsql()) return (null, Conflict(new { error = "The database explorer needs the PostgreSQL database." }));
        if (name == DataModes.Live) return (new Target(name, live, null), null);
        var demo = services.GetService<DemoDatabase>();
        if (demo is null) return (null, Conflict(new { error = "No demo database is configured (ConnectionStrings__Demo)." }));
        var ctx = demo.Open();
        return (new Target(name, ctx, ctx), null);
    }
}

public sealed record DbColumn(string Name, string Type, bool Nullable, string? Default, bool Hidden);
public sealed record DbForeignKey(string Name, string[] Columns, string RefSchema, string RefTable, string[] RefColumns);
public sealed record DbIndex(string Name, string Definition, bool Unique);
public sealed record DbGrant(string Role, List<string> Privileges);
public sealed record DbTable(uint Oid, string Schema, string Name, string? Comment, long ApproxRows, long Bytes, string Owner)
{
    public List<DbColumn> Columns { get; } = [];
    public string[] PrimaryKey { get; set; } = [];
    public List<DbForeignKey> ForeignKeys { get; } = [];
    public List<DbIndex> Indexes { get; } = [];
    public List<DbGrant> Grants { get; } = [];
}
public sealed record DbLogin(string Role, bool Admin);
public sealed record DbPreview(string Schema, string Table, string[] Columns, string[] HiddenColumns, List<string?[]> Rows);

public static partial class DatabaseCatalog
{
    public const int MaxPreviewRows = 25;
    private const int MaxCellLength = 300;

    // Values of these columns never leave the server, even to admins.
    [GeneratedRegex("password|secret|token|key|hash|credential|conn|cipher|salt|private", RegexOptions.IgnoreCase)]
    private static partial Regex SecretLike();

    public static bool IsSecretLike(string column) => SecretLike().IsMatch(column);

    /// <summary>Exact, case-sensitive match against the catalog; anything else (quotes, dots, SQL) simply isn't found.</summary>
    public static DbTable? Find(IEnumerable<DbTable> tables, string? schema, string? table)
        => tables.FirstOrDefault(t => t.Schema == schema && t.Name == table);

    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    /// <summary>Every value as text so any column type reads the same way; secret-like columns are left out of the SELECT.</summary>
    public static string PreviewSql(DbTable table)
    {
        var shown = table.Columns.Where(c => !c.Hidden).Select(c => $"{Quote(c.Name)}::text").ToList();
        return $"SELECT {(shown.Count == 0 ? "NULL" : string.Join(", ", shown))} FROM {Quote(table.Schema)}.{Quote(table.Name)} LIMIT {MaxPreviewRows}";
    }

    /// <summary>Runs <paramref name="work"/> in a READ ONLY transaction with a short statement timeout, then rolls back.</summary>
    public static async Task<T> RunReadOnlyAsync<T>(SamSyncDbContext db, Func<NpgsqlConnection, Task<T>> work, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            return await RunReadOnlyAsync((NpgsqlConnection)db.Database.GetDbConnection(), work, ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public static async Task<T> RunReadOnlyAsync<T>(NpgsqlConnection conn, Func<NpgsqlConnection, Task<T>> work, CancellationToken ct)
    {
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var set = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '10s'", conn, tx))
            await set.ExecuteNonQueryAsync(ct);
        try
        {
            return await work(conn);
        }
        finally
        {
            await tx.RollbackAsync(CancellationToken.None);
        }
    }

    public static async Task<DbPreview> PreviewAsync(NpgsqlConnection conn, DbTable table, CancellationToken ct)
    {
        var rows = new List<string?[]>();
        await using var cmd = new NpgsqlCommand(PreviewSql(table), conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var shown = table.Columns.Where(c => !c.Hidden).Select(c => c.Name).ToArray();
        while (await reader.ReadAsync(ct))
        {
            var row = new string?[shown.Length];
            for (var i = 0; i < shown.Length; i++)
            {
                var value = reader.IsDBNull(i) ? null : reader.GetString(i);
                row[i] = value is { Length: > MaxCellLength } ? value[..MaxCellLength] + "…" : value;
            }
            rows.Add(row);
        }
        return new DbPreview(table.Schema, table.Name, shown, table.Columns.Where(c => c.Hidden).Select(c => c.Name).ToArray(), rows);
    }

    /// <summary>
    /// Issue #37: the role this connection signs in as, and whether it is an admin (superuser or Azure's azure_pg_admin) that table
    /// grants don't restrict. shortcut: assumes every app signs in like the admin console does, true in Azure today.
    /// </summary>
    public static async Task<DbLogin> ConnectedAsAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT current_user::text, r.rolsuper OR EXISTS (
                SELECT 1 FROM pg_roles a WHERE a.rolname = 'azure_pg_admin' AND pg_has_role(current_user, a.oid, 'MEMBER'))
            FROM pg_roles r WHERE r.rolname = current_user
            """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new DbLogin(reader.GetString(0), reader.GetBoolean(1));
    }

    private const string TableFilter = "c.relkind IN ('r','p') AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\\_%'";

    public static async Task<List<DbTable>> ReadAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        var tables = new Dictionary<uint, DbTable>();
        await Each(conn, $"""
            SELECT c.oid, n.nspname, c.relname, obj_description(c.oid, 'pg_class'),
                   CASE WHEN c.reltuples >= 0 THEN c.reltuples::bigint ELSE COALESCE(s.n_live_tup, 0) END,
                   pg_total_relation_size(c.oid), pg_get_userbyid(c.relowner)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace LEFT JOIN pg_stat_all_tables s ON s.relid = c.oid
            WHERE {TableFilter} ORDER BY n.nspname, c.relname
            """, r => tables[r.GetFieldValue<uint>(0)] = new DbTable(r.GetFieldValue<uint>(0), r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.GetInt64(4), r.GetInt64(5), r.GetString(6)), ct);

        await Each(conn, $"""
            SELECT a.attrelid, a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull, pg_get_expr(d.adbin, d.adrelid)
            FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE {TableFilter} AND a.attnum > 0 AND NOT a.attisdropped ORDER BY a.attrelid, a.attnum
            """, r =>
            {
                var name = r.GetString(1);
                var table = tables[r.GetFieldValue<uint>(0)];
                // The live data lock (db/171): none of its values are ever shown
                var hidden = IsSecretLike(name) || table is { Schema: "platform", Name: "live_lock" };
                table.Columns.Add(new DbColumn(name, r.GetString(2), r.GetBoolean(3), r.IsDBNull(4) ? null : r.GetString(4), hidden));
            }, ct);

        await Each(conn, $"""
            SELECT con.conrelid, con.conname, con.contype::text,
                   ARRAY(SELECT a.attname::text FROM unnest(con.conkey) WITH ORDINALITY k(num, ord) JOIN pg_attribute a ON a.attrelid = con.conrelid AND a.attnum = k.num ORDER BY k.ord),
                   fn.nspname, fc.relname,
                   ARRAY(SELECT a.attname::text FROM unnest(con.confkey) WITH ORDINALITY k(num, ord) JOIN pg_attribute a ON a.attrelid = con.confrelid AND a.attnum = k.num ORDER BY k.ord)
            FROM pg_constraint con JOIN pg_class c ON c.oid = con.conrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_class fc ON fc.oid = con.confrelid LEFT JOIN pg_namespace fn ON fn.oid = fc.relnamespace
            WHERE {TableFilter} AND con.contype IN ('p', 'f') ORDER BY con.conname
            """, r =>
            {
                var t = tables[r.GetFieldValue<uint>(0)];
                var columns = r.GetFieldValue<string[]>(3);
                if (r.GetString(2) == "p") t.PrimaryKey = columns;
                else t.ForeignKeys.Add(new DbForeignKey(r.GetString(1), columns, r.GetString(4), r.GetString(5), r.GetFieldValue<string[]>(6)));
            }, ct);

        await Each(conn, $"""
            SELECT i.indrelid, ic.relname, pg_get_indexdef(i.indexrelid), i.indisunique
            FROM pg_index i JOIN pg_class ic ON ic.oid = i.indexrelid JOIN pg_class c ON c.oid = i.indrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE {TableFilter} ORDER BY ic.relname
            """, r => tables[r.GetFieldValue<uint>(0)].Indexes.Add(new DbIndex(r.GetString(1), r.GetString(2), r.GetBoolean(3))), ct);

        // Table grants from relacl, plus column-only grants (e.g. UPDATE on two columns) from attacl. Grantee 0 is PUBLIC.
        await Each(conn, $"""
            SELECT g.oid, CASE WHEN g.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(g.grantee) END, g.privilege
            FROM (
                SELECT c.oid, a.grantee, a.privilege_type AS privilege
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace, aclexplode(c.relacl) a
                WHERE {TableFilter}
                UNION ALL
                SELECT c.oid, a.grantee, a.privilege_type || ' (' || string_agg(att.attname::text, ', ' ORDER BY att.attnum) || ')'
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace JOIN pg_attribute att ON att.attrelid = c.oid, aclexplode(att.attacl) a
                WHERE {TableFilter} AND att.attacl IS NOT NULL
                GROUP BY c.oid, a.grantee, a.privilege_type
            ) g ORDER BY 2, 3
            """, r =>
            {
                var t = tables[r.GetFieldValue<uint>(0)];
                var role = r.GetString(1);
                var grant = t.Grants.FirstOrDefault(g => g.Role == role);
                if (grant is null) t.Grants.Add(grant = new DbGrant(role, []));
                grant.Privileges.Add(r.GetString(2));
            }, ct);

        return [.. tables.Values];
    }

    private static async Task Each(NpgsqlConnection conn, string sql, Action<NpgsqlDataReader> row, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) row(reader);
    }
}
