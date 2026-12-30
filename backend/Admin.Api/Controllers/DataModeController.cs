using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Opens the separate demo database (ConnectionStrings__Demo). Registered only when it's configured.</summary>
public sealed class DemoDatabase(Func<SamSyncDbContext> open)
{
    public SamSyncDbContext Open() => open();
}

/// <summary>
/// Issue #140: the live/demo data switch for SAMSync and ORBIT. Issue #784: demo is the default, and live is unlocked by hand
/// with a separate password (platform.live_lock, db/171). Locking needs no password and always works.
/// </summary>
[ApiController]
[Route("api/data-mode")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class DataModeController(IServiceProvider services) : ControllerBase
{
    public sealed record SetDataModePayload(string Mode, string? Password = null);
    public sealed record SetPasswordPayload(string? Current = null, string? Next = null);

    private const string NeedsPostgres = "The data switch needs the PostgreSQL database.";

    private sealed record LockRow(string? PasswordHash, int FailedCount, int SecondsLeft);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return Ok(new { mode = DataModes.Live, available = false, demoConfigured = false, passwordSet = false });
        var row = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == DataModes.SettingKey, ct);
        var updatedBy = row?.UpdatedByUserId is { } uid
            ? await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        var passwordSet = db.Database.IsNpgsql() && (await db.Database
            .SqlQueryRaw<bool>("SELECT password_hash IS NOT NULL AS \"Value\" FROM platform.live_lock WHERE id = 1").ToListAsync(ct)).Contains(true);
        return Ok(new
        {
            // Unset or unreadable means SAMSync and ORBIT refuse to show data; say so rather than guessing.
            mode = DataModes.IsKnown(row?.Value) ? row!.Value : "unset",
            available = true,
            demoConfigured = services.GetService<DemoDatabase>() is not null,
            passwordSet,
            updatedAt = row?.UpdatedAt,
            updatedBy,
        });
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SetDataModePayload payload, CancellationToken ct)
    {
        var mode = payload.Mode?.Trim().ToLowerInvariant();
        if (!DataModes.IsKnown(mode)) return BadRequest(new { error = "Mode must be 'live' or 'demo'." });
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return Conflict(new { error = NeedsPostgres });

        if (mode == DataModes.Demo)
        {
            // A broken demo database must never leave live showing: Sync and ORBIT then show nothing
            var warning = await PrepareDemoAsync(db, ct);
            var updatedAt = await WriteModeAsync(db, DataModes.Demo, "LiveLocked", ct);
            await db.SaveChangesAsync(ct);
            return Ok(new { mode, updatedAt, warning });
        }

        if (!db.Database.IsNpgsql()) return Conflict(new { error = NeedsPostgres });
        return await WithLockRowAsync(db, async row =>
        {
            if (row.PasswordHash is null) return Conflict(new { error = "Set an unlock password first." });
            if (await RefusalAsync(db, row, payload.Password, "unlock", ct) is { } refused) return refused;
            return Ok(new { mode, updatedAt = await WriteModeAsync(db, DataModes.Live, "LiveUnlocked", ct) });
        }, ct);
    }

    [HttpPut("password")]
    public async Task<IActionResult> SetPassword([FromBody] SetPasswordPayload payload, CancellationToken ct)
    {
        if (PasswordRules.Problem(payload.Next) is { } problem) return BadRequest(new { error = problem });
        var db = services.GetService<SamSyncDbContext>();
        if (db is null || !db.Database.IsNpgsql()) return Conflict(new { error = NeedsPostgres });
        var hash = PasswordHashing.HashPassword(payload.Next!);
        return await WithLockRowAsync(db, async row =>
        {
            if (row.PasswordHash is not null && await RefusalAsync(db, row, payload.Current, "password change", ct) is { } refused) return refused;
            await db.Database.ExecuteSqlAsync($"UPDATE platform.live_lock SET password_hash = {hash}, failed_count = 0, refused_until = NULL WHERE id = 1", ct);
            Audit(db, "UnlockPasswordChanged", "platform", "live_lock", new { first = row.PasswordHash is null });
            return Ok(new { passwordSet = true });
        }, ct);
    }

    /// <summary>
    /// Runs with the one lock row held, so tries made at the same moment are counted one after another. What
    /// <paramref name="work"/> saves commits with the count.
    /// </summary>
    private Task<IActionResult> WithLockRowAsync(SamSyncDbContext db, Func<LockRow, Task<IActionResult>> work, CancellationToken ct)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Makes the row if it was deleted (a forgotten password), and locks it either way
            await db.Database.ExecuteSqlRawAsync("INSERT INTO platform.live_lock (id) VALUES (1) ON CONFLICT (id) DO UPDATE SET id = 1", ct);
            var row = (await db.Database.SqlQueryRaw<LockRow>("""
                SELECT password_hash, failed_count,
                       GREATEST(0, CEIL(EXTRACT(EPOCH FROM COALESCE(refused_until - clock_timestamp(), interval '0'))))::int AS seconds_left
                  FROM platform.live_lock WHERE id = 1
                """).ToListAsync(ct)).Single();
            var result = await work(row);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        });

    /// <summary>Null when the password is right. Wrong ones are counted across everyone, as LoginLockout counts sign-ins.</summary>
    private async Task<IActionResult?> RefusalAsync(SamSyncDbContext db, LockRow row, string? password, string tryingTo, CancellationToken ct)
    {
        if (row.SecondsLeft > 0)
        {
            Audit(db, "LiveUnlockRefused", "platform", "live_lock", new { tryingTo, reason = "too many wrong passwords" });
            var minutes = (row.SecondsLeft + 59) / 60;
            Response.Headers.RetryAfter = row.SecondsLeft.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { error = $"Too many wrong passwords. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}." });
        }
        if (password is { Length: <= PasswordRules.MaxLength } && PasswordHashing.VerifyPassword(row.PasswordHash!, password))
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE platform.live_lock SET failed_count = 0, refused_until = NULL WHERE id = 1", ct);
            return null;
        }
        var locks = row.FailedCount + 1 >= LoginLockout.MaxFailedAttempts;
        var failed = locks ? 0 : row.FailedCount + 1;
        var lockFor = LoginLockout.Duration;
        await db.Database.ExecuteSqlAsync(
            $"UPDATE platform.live_lock SET failed_count = {failed}, refused_until = CASE WHEN {locks} THEN clock_timestamp() + {lockFor} END WHERE id = 1", ct);
        Audit(db, "LiveUnlockRefused", "platform", "live_lock", new { tryingTo, reason = "wrong password" });
        return StatusCode(StatusCodes.Status403Forbidden, new { error = "That's not the unlock password." });
    }

    /// <summary>Checks the demo database and copies staff and reference data into it. Returns what's wrong, or null.</summary>
    private async Task<string?> PrepareDemoAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var demoDb = services.GetService<DemoDatabase>();
        if (demoDb is null) return "No demo database is configured (ConnectionStrings__Demo), so Sync and ORBIT show nothing.";
        try
        {
            await using var demo = demoDb.Open();
            if (!await demo.Accounts.AsNoTracking().AnyAsync(ct))
                return "The demo database has no customers. Run db/apply-db.ps1 -Demo.";
            await DemoUserMirror.SyncAsync(db, demo, ct);
            await DemoReferenceMirror.SyncAsync(db, demo, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return $"The demo database isn't reachable or isn't set up: {ex.GetType().Name}.";
        }
    }

    private async Task<DateTimeOffset> WriteModeAsync(SamSyncDbContext db, string mode, string action, CancellationToken ct)
    {
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == DataModes.SettingKey, ct);
        var previous = row?.Value;
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = DataModes.SettingKey });
        row.Value = mode;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = ActorId;
        Audit(db, action, "shared", "app_settings", new { from = previous, to = mode });
        return row.UpdatedAt;
    }

    private Guid? ActorId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private void Audit(SamSyncDbContext db, string action, string schema, string table, object diff)
        => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = ActorId,
            SourceApp = "admin",
            Action = action,
            EntitySchema = schema,
            EntityTable = table,
            DiffJson = JsonSerializer.Serialize(diff),
            OccurredAt = DateTimeOffset.UtcNow,
        });
}
