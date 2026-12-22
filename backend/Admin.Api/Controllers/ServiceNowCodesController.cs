using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace Admin.Api.Controllers;

/// <summary>Issue #21: which ServiceNow code each SAMSync label becomes. Admins only; the whole table is saved at once and audited.</summary>
[ApiController]
[Route("api/servicenow-codes")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class ServiceNowCodesController(IServiceProvider services) : ControllerBase
{
    public sealed record Payload(List<ServiceNowCodeMapping>? Mappings);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is not null)
            return Ok(new { mappings = await db.ServiceNowCodeMappings.AsNoTracking().OrderBy(m => m.Field).ThenBy(m => m.Label).ToListAsync(ct) });
        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot) return Ok(new { mappings = store.ServiceNowCodeMappings.ToList() });
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] Payload payload, CancellationToken ct)
    {
        if (payload.Mappings is not { Count: <= 500 } rows) return BadRequest(new { error = "Send up to 500 mappings." });
        var clean = rows.Select(m => new ServiceNowCodeMapping { Field = m?.Field ?? "", Label = (m?.Label ?? "").Trim(), Code = (m?.Code ?? "").Trim() }).ToList();
        if (clean.Any(m => !ServiceNowCodes.Fields.Contains(m.Field) || m.Label.Length is 0 or > 200 || m.Code.Length is 0 or > 200))
            return BadRequest(new { error = "Every row needs a field, a SAMSync label and a ServiceNow code." });
        if (clean.DistinctBy(m => (m.Field, m.Label.ToLowerInvariant())).Count() != clean.Count)
            return BadRequest(new { error = "The same label is listed twice." });

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                store.ServiceNowCodeMappings.Clear();
                store.ServiceNowCodeMappings.AddRange(clean);
            }
            return Ok(new { mappings = clean });
        }

        var before = await db.ServiceNowCodeMappings.ToListAsync(ct);
        db.ServiceNowCodeMappings.RemoveRange(before);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null,
            SourceApp = "admin",
            Action = "ServiceNowCodesChanged",
            EntitySchema = "platform",
            EntityTable = "servicenow_code_mappings",
            DiffJson = JsonSerializer.Serialize(new { from = before, to = clean }),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        // Two saves in one transaction: a row that is both removed and added has the same key
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        db.ServiceNowCodeMappings.AddRange(clean);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { mappings = clean });
    }
}
