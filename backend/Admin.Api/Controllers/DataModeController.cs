using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Opens the separate demo database (ConnectionStrings__Demo). Registered only when it's configured.</summary>
public sealed class DemoDatabase(Func<PlatformDbContext> open)
{
    public PlatformDbContext Open() => open();
}

/// <summary>
/// Issue #140: the live/demo data switch for SAMSync and ORBIT. The admin console itself always shows live data.
/// Switching to demo checks the demo database is reachable and set up first, and copies the staff directory into it.
/// </summary>
[ApiController]
[Route("api/data-mode")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class DataModeController(IServiceProvider services) : ControllerBase
{
    public sealed record SetDataModePayload(string Mode);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Ok(new { mode = DataModes.Live, available = false, demoConfigured = false });
        var row = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == DataModes.SettingKey, ct);
        var updatedBy = row?.UpdatedByUserId is { } uid
            ? await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        return Ok(new
        {
            // Unset or unreadable means SAMSync and ORBIT refuse to show data; say so rather than guessing.
            mode = DataModes.IsKnown(row?.Value) ? row!.Value : "unset",
            available = true,
            demoConfigured = services.GetService<DemoDatabase>() is not null,
            updatedAt = row?.UpdatedAt,
            updatedBy,
        });
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SetDataModePayload payload, CancellationToken ct)
    {
        var mode = payload.Mode?.Trim().ToLowerInvariant();
        if (!DataModes.IsKnown(mode)) return BadRequest(new { error = "Mode must be 'live' or 'demo'." });
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Conflict(new { error = "The data switch needs the PostgreSQL database." });

        if (mode == DataModes.Demo)
        {
            var demoDb = services.GetService<DemoDatabase>();
            if (demoDb is null) return Conflict(new { error = "No demo database is configured (ConnectionStrings__Demo)." });
            try
            {
                await using var demo = demoDb.Open();
                if (!await demo.Accounts.AsNoTracking().AnyAsync(ct))
                    return Conflict(new { error = "The demo database has no customers. Run db/apply-db.ps1 -Demo first." });
                await DemoUserMirror.SyncAsync(db, demo, ct);
                await DemoReferenceMirror.SyncAsync(db, demo, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Conflict(new { error = $"The demo database isn't reachable or isn't set up: {ex.GetType().Name}." });
            }
        }

        var actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == DataModes.SettingKey, ct);
        var previous = row?.Value;
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = DataModes.SettingKey });
        row.Value = mode!;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = actorId;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = "DataModeChanged",
            EntitySchema = "shared",
            EntityTable = "app_settings",
            DiffJson = JsonSerializer.Serialize(new { from = previous, to = mode }),
            OccurredAt = row.UpdatedAt,
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { mode, updatedAt = row.UpdatedAt });
    }
}
