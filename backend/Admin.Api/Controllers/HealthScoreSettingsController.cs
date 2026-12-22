using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Issue #172: when each customer warning sign shows in SAMSync. Admins only; every change is audited. The health score itself is ORBIT's.</summary>
[ApiController]
[Route("api/health-score")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class HealthScoreSettingsController(IServiceProvider services) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Ok(new { available = false, settings = new HealthScoreSettings(), defaults = new HealthScoreSettings() });
        var json = await db.AppSettings.AsNoTracking().Where(s => s.Key == HealthScoreSettings.Key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return Ok(new { available = true, settings = HealthScoreSettings.Parse(json), defaults = new HealthScoreSettings() });
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] HealthScoreSettings payload, CancellationToken ct)
    {
        if (payload.Validate() is { } error) return BadRequest(new { error });
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Conflict(new { error = "Warning sign settings need the PostgreSQL database." });

        var actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        var now = DateTimeOffset.UtcNow;
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == HealthScoreSettings.Key, ct);
        var before = row?.Value;
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = HealthScoreSettings.Key });
        row.Value = payload.ToJson();
        row.UpdatedAt = now;
        row.UpdatedByUserId = actorId;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = "HealthScoreSettingsChanged",
            EntitySchema = "shared",
            EntityTable = "app_settings",
            DiffJson = JsonSerializer.Serialize(new { from = before, to = row.Value }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);
        return Ok(payload);
    }
}
