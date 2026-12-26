using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #202: configurable SOW approval policy and designated approvers stored in shared.app_settings.
/// Admins only; every change is audited.
/// </summary>
[ApiController]
[Route("api/sow-approval")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class SowApprovalSettingsController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record UpdatePayload(bool RequireApprovalForFinal, IReadOnlyList<Guid>? DesignatedApproverUserIds);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db)
        {
            return Ok(new
            {
                available = false,
                requireApprovalForFinal = false,
                designatedApproverUserIds = Array.Empty<Guid>(),
                eligibleApprovers = Array.Empty<object>(),
            });
        }

        var settings = await SowApprovalSettings.ReadAsync(db, ct);
        var eligibleApprovers = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null && (u.AppRole == Roles.Admin || u.AppRole == Roles.Lead))
            .OrderBy(u => u.FullName)
            .Select(u => new { id = u.Id, fullName = u.FullName, email = u.Email, role = u.AppRole })
            .ToListAsync(ct);

        return Ok(new
        {
            available = true,
            requireApprovalForFinal = settings.RequireApprovalForFinal,
            designatedApproverUserIds = settings.DesignatedApproverUserIds,
            eligibleApprovers,
        });
    }

    [HttpPut]
    public async Task<IActionResult> Put([FromBody] UpdatePayload? payload, CancellationToken ct)
    {
        if (payload is null) return BadRequest(new { error = "Send the SOW approval settings." });
        if (services.GetService<PlatformDbContext>() is not { } db)
            return Conflict(new { error = "SOW approval settings need the PostgreSQL database." });

        var requestedIds = (payload.DesignatedApproverUserIds ?? []).Distinct().ToList();
        var eligibleIds = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null && (u.AppRole == Roles.Admin || u.AppRole == Roles.Lead))
            .Select(u => u.Id)
            .ToListAsync(ct);
        var eligibleSet = eligibleIds.ToHashSet();
        if (requestedIds.Any(id => !eligibleSet.Contains(id)))
            return BadRequest(new { error = "Every designated approver must be an active Lead or Admin user." });

        var updated = new SowApprovalSettings
        {
            RequireApprovalForFinal = payload.RequireApprovalForFinal,
            DesignatedApproverUserIds = requestedIds,
        };

        var actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        var now = DateTimeOffset.UtcNow;
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == SowApprovalSettings.Key, ct);
        var before = row?.Value;
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = SowApprovalSettings.Key });
        row.Value = JsonSerializer.Serialize(updated, Json);
        row.UpdatedAt = now;
        row.UpdatedByUserId = actorId;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = "SowApprovalSettingsChanged",
            EntitySchema = "shared",
            EntityTable = "app_settings",
            DiffJson = JsonSerializer.Serialize(new { key = SowApprovalSettings.Key, from = before, to = row.Value }, Json),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            requireApprovalForFinal = updated.RequireApprovalForFinal,
            designatedApproverUserIds = updated.DesignatedApproverUserIds,
        });
    }
}
