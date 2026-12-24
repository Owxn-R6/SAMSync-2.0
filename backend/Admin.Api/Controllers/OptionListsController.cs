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
/// Issue #488: admins add, rename, retire and order the values of Sync's dropdown lists (OptionLists). The lists are
/// reference data: they're saved to the live database and copied to the demo one. A rename also changes the records
/// holding the old value, in both; a retired value stays on its records but isn't offered.
/// </summary>
[ApiController]
[Route("api/option-lists")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class OptionListsController(IServiceProvider services) : ControllerBase
{
    public sealed record ValuePayload(string? Name, bool? IsActive);
    public sealed record OrderPayload(List<Guid>? Ids);

    private const int MaxLength = 200;

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db) return NoDatabase();
        var categories = OptionLists.All.Select(l => l.Category).ToList();
        var rows = await db.LookupCatalog.AsNoTracking().Where(l => categories.Contains(l.Category))
            .OrderBy(l => l.SortOrder).ThenBy(l => l.DisplayName).ToListAsync(ct);
        return Ok(OptionLists.All.Select(l => new
        {
            category = l.Category,
            label = l.Label,
            values = rows.Where(r => r.Category == l.Category).Select(r => new { id = r.Id, name = r.DisplayName, isActive = r.IsActive }),
        }));
    }

    [HttpPost("{category}")]
    public async Task<IActionResult> Add(string category, [FromBody] ValuePayload payload, CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db) return NoDatabase();
        if (!OptionLists.IsList(category)) return NotFound();
        if (Clean(payload.Name) is not { } name) return BadRequest(new { error = $"Give a value of up to {MaxLength} characters." });
        var rows = await db.LookupCatalog.Where(l => l.Category == category).ToListAsync(ct);
        if (Same(rows, name, null) is { } taken)
            return Conflict(new { error = taken.IsActive ? $"\"{taken.DisplayName}\" is already on the list." : $"\"{taken.DisplayName}\" is on the list but retired. Bring it back instead." });

        var now = DateTimeOffset.UtcNow;
        var item = new SamLookupItem
        {
            Id = Guid.NewGuid(),
            Category = category,
            Code = $"v_{Guid.NewGuid():N}",
            DisplayName = name,
            SortOrder = rows.Count == 0 ? 10 : rows.Max(r => r.SortOrder) + 10,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.LookupCatalog.Add(item);
        Audit(db, "OptionListValueAdded", item.Id, new { category, name });
        await db.SaveChangesAsync(ct);
        await MirrorAsync(db, ct);
        return Ok(new { id = item.Id, name, isActive = true });
    }

    /// <summary>Renames the value, retires it (isActive false) or brings it back (true).</summary>
    [HttpPut("{category}/{id:guid}")]
    public async Task<IActionResult> Change(string category, Guid id, [FromBody] ValuePayload payload, CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db) return NoDatabase();
        if (!OptionLists.IsList(category)) return NotFound();
        var item = await db.LookupCatalog.FirstOrDefaultAsync(l => l.Id == id && l.Category == category, ct);
        if (item is null) return NotFound();

        var from = item.DisplayName;
        var name = payload.Name is null ? from : Clean(payload.Name);
        if (name is null) return BadRequest(new { error = $"Give a value of up to {MaxLength} characters." });
        if (name != from && Same(await db.LookupCatalog.Where(l => l.Category == category).ToListAsync(ct), name, id) is { } taken)
            return Conflict(new { error = $"\"{taken.DisplayName}\" is already on the list." });

        var isActive = payload.IsActive ?? item.IsActive;
        if (name == from && isActive == item.IsActive) return Ok(new { id, name, isActive, records = 0 });
        if (!isActive && item.IsActive && await db.LookupCatalog.CountAsync(l => l.Category == category && l.IsActive, ct) == 1)
            return Conflict(new { error = "Keep at least one value on the list." });

        (item.DisplayName, item.IsActive, item.UpdatedAt) = (name, isActive, DateTimeOffset.UtcNow);
        Audit(db, name != from ? "OptionListValueRenamed" : isActive ? "OptionListValueRestored" : "OptionListValueRetired", id,
            new { category, from, to = name, isActive });
        await db.SaveChangesAsync(ct);

        var records = 0;
        if (name != from)
        {
            records = await OptionLists.RenameOnRecordsAsync(db, category, from, name, ct);
            if (services.GetService<DemoDatabase>() is { } demoDb)
            {
                await using var demo = demoDb.Open();
                await OptionLists.RenameOnRecordsAsync(demo, category, from, name, ct);
            }
        }
        await MirrorAsync(db, ct);
        return Ok(new { id, name, isActive, records });
    }

    /// <summary>Saves the order of the list: every value's id, first to last.</summary>
    [HttpPut("{category}/order")]
    public async Task<IActionResult> Order(string category, [FromBody] OrderPayload payload, CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db) return NoDatabase();
        if (!OptionLists.IsList(category)) return NotFound();
        var rows = await db.LookupCatalog.Where(l => l.Category == category).ToListAsync(ct);
        var ids = payload.Ids ?? [];
        if (ids.Count != rows.Count || !rows.All(r => ids.Contains(r.Id)))
            return BadRequest(new { error = "Send every value of the list once, in the new order." });

        var now = DateTimeOffset.UtcNow;
        foreach (var r in rows) (r.SortOrder, r.UpdatedAt) = ((ids.IndexOf(r.Id) + 1) * 10, now);
        Audit(db, "OptionListReordered", null, new { category, order = ids.Select(i => rows.First(r => r.Id == i).DisplayName) });
        await db.SaveChangesAsync(ct);
        await MirrorAsync(db, ct);
        return NoContent();
    }

    private static string? Clean(string? value)
    {
        var tidy = OptionLists.Tidy(value ?? "");
        return tidy.Length is 0 or > MaxLength ? null : tidy;
    }

    private static SamLookupItem? Same(IEnumerable<SamLookupItem> rows, string name, Guid? except) =>
        rows.FirstOrDefault(r => r.Id != except && string.Equals(OptionLists.Tidy(r.DisplayName), name, StringComparison.OrdinalIgnoreCase));

    private void Audit(PlatformDbContext db, string action, Guid? id, object diff) => db.AuditLogs.Add(new SharedAuditLog
    {
        Id = Guid.NewGuid(),
        ActorUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ? actor : null,
        SourceApp = "admin",
        Action = action,
        EntitySchema = "samsync",
        EntityTable = "lookup_catalog",
        EntityId = id,
        DiffJson = JsonSerializer.Serialize(diff),
        OccurredAt = DateTimeOffset.UtcNow,
    });

    // Demo mode reads lists from live already; the copy keeps demo rows that point at a value valid on their own.
    private async Task MirrorAsync(PlatformDbContext db, CancellationToken ct)
    {
        if (services.GetService<DemoDatabase>() is not { } demoDb) return;
        await using var demo = demoDb.Open();
        await DemoReferenceMirror.SyncAsync(db, demo, ct);
    }

    private ConflictObjectResult NoDatabase() => Conflict(new { error = "Dropdown lists need the PostgreSQL database." });
}
