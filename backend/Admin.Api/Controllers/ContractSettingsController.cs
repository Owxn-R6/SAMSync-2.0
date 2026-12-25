using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #547: the SLA policies a managed service contract can pick, and the consultancy project templates (and #551 playbooks). Each list is one
/// shared.app_settings row in the live database, which Sync reads in both data modes. Admins only; every change is audited.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class ContractSettingsController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpGet("sla-policies")]
    public Task<IActionResult> GetSlaPolicies(CancellationToken ct)
        => GetAsync(SlaPolicy.Key, SlaPolicy.Parse, new EscalationThresholds(), ct);

    [HttpPut("sla-policies")]
    public Task<IActionResult> SetSlaPolicies([FromBody] List<SlaPolicy>? payload, CancellationToken ct)
        => SetAsync(SlaPolicy.Key, payload, SlaPolicy.Validate, "SlaPoliciesChanged", ct);

    [HttpGet("project-templates")]
    public Task<IActionResult> GetProjectTemplates(CancellationToken ct) => GetAsync(ProjectTemplate.Key, ProjectTemplate.Parse, null, ct);

    [HttpPut("project-templates")]
    public Task<IActionResult> SetProjectTemplates([FromBody] List<ProjectTemplate>? payload, CancellationToken ct)
        => SetAsync(ProjectTemplate.Key, payload, ProjectTemplate.Validate, "ProjectTemplatesChanged", ct);

    /// <summary>Issue #551: the playbooks started on an account by hand or by a rule's "start_playbook" action.</summary>
    [HttpGet("playbooks")]
    public Task<IActionResult> GetPlaybooks(CancellationToken ct) => GetAsync(Playbook.Key, Playbook.Parse, null, ct);

    [HttpPut("playbooks")]
    public Task<IActionResult> SetPlaybooks([FromBody] List<Playbook>? payload, CancellationToken ct)
        => SetAsync(Playbook.Key, payload, Playbook.Validate, "PlaybooksChanged", ct);

    private async Task<IActionResult> GetAsync<T>(string key, Func<string?, IReadOnlyList<T>> parse, object? defaults, CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db) return Ok(new { available = false, items = Array.Empty<T>(), defaults });
        var json = await db.AppSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return Ok(new { available = true, items = parse(json), defaults });
    }

    private async Task<IActionResult> SetAsync<T>(string key, List<T>? payload, Func<IReadOnlyList<T>, string?> validate, string action, CancellationToken ct)
        where T : class
    {
        if (payload is null || payload.Contains(null!)) return BadRequest(new { error = "Send the whole list." });
        if (validate(payload) is { } error) return BadRequest(new { error });
        if (services.GetService<PlatformDbContext>() is not { } db) return Conflict(new { error = "These settings need the PostgreSQL database." });

        var actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        var now = DateTimeOffset.UtcNow;
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        var before = row?.Value;
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = key });
        row.Value = JsonSerializer.Serialize(payload, Json);
        row.UpdatedAt = now;
        row.UpdatedByUserId = actorId;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = action,
            EntitySchema = "shared",
            EntityTable = "app_settings",
            DiffJson = JsonSerializer.Serialize(new { key, from = before, to = row.Value }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);
        return Ok(payload);
    }
}
