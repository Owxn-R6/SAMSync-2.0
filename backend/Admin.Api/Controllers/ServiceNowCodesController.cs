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
[LiveDataOnly]
public sealed class ServiceNowCodesController(IServiceProvider services) : ControllerBase
{
    public sealed record Payload(List<ServiceNowCodeMapping>? Mappings);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is not null)
            return Ok(new { mappings = await db.ServiceNowCodeMappings.AsNoTracking().OrderBy(m => m.Field).ThenBy(m => m.Label).ToListAsync(ct) });
        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot) return Ok(new { mappings = store.ServiceNowCodeMappings.ToList() });
    }

    /// <summary>The priority and state codes in the ServiceNow cases already brought in. Offered in the table; nothing is saved here.</summary>
    [HttpGet("found")]
    public async Task<IActionResult> Found(CancellationToken ct)
    {
        List<string> records;
        if (services.GetService<SamSyncDbContext>() is { } db)
        {
            // The newest say which codes are in use now, and a cap keeps one click cheap
            records = await db.ConnectorRecords.AsNoTracking()
                .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "cases" && r.ArchivedAt == null)
                .OrderByDescending(r => r.SyncedAt).Take(5000)
                .Select(r => r.PayloadJson).ToListAsync(ct);
        }
        else
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot) records = [.. store.ServiceNowCaseRecords];
        }
        var (mappings, unclear) = ServiceNowCodes.FoundIn(records);
        return Ok(new { mappings, unclear, cases = records.Count });
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] Payload payload, CancellationToken ct)
    {
        if (payload.Mappings is not { Count: <= 500 } rows) return BadRequest(new { error = "Send up to 500 mappings." });
        var clean = rows.Select(m => new ServiceNowCodeMapping { Field = m?.Field ?? "", Label = (m?.Label ?? "").Trim(), Code = (m?.Code ?? "").Trim() }).ToList();
        if (clean.Any(m => !ServiceNowCodes.Fields.Contains(m.Field) || m.Label.Length is 0 or > 200 || m.Code.Length is 0 or > 200))
            return BadRequest(new { error = "Every row needs a field, a Sync label and a ServiceNow code." });
        if (clean.DistinctBy(m => (m.Field, m.Label.ToLowerInvariant())).Count() != clean.Count)
            return BadRequest(new { error = "The same label is listed twice." });

        var db = services.GetService<SamSyncDbContext>();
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

        // Issue #500: a transaction of our own has to run inside the retrying execution strategy, or Npgsql refuses it.
        // A retry starts again from what the database holds.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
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
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            await db.SaveChangesAsync(ct);
            db.ServiceNowCodeMappings.AddRange(clean);
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        });
        return Ok(new { mappings = clean });
    }
}
