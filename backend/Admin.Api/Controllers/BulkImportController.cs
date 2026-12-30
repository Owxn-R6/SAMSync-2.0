using Admin.Api.Auth;
using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #403: the Import page. A dry run shows what each row would do and writes nothing; applying runs the same plan
/// again and saves it with its batch in one transaction; a batch can be undone while its records are as it left them.
/// Always the live database, like the rest of the Admin console.
/// </summary>
[ApiController]
[Route("api/bulk-import")]
[Authorize(Policy = BulkData.Policy)]
[LiveDataOnly]
public sealed class BulkImportController(IServiceProvider services) : ControllerBase
{
    public sealed record MappingPayload(string? RecordType, string? Name, Dictionary<string, string>? Mapping);

    private Guid? ActorId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();

    private static ObjectResult NoDatabase() => new ConflictObjectResult(new { error = "Importing needs the PostgreSQL database." });

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = Db;
        return Ok(new
        {
            maxFileBytes = BulkImport.MaxFileBytes,
            maxRows = BulkImport.MaxRows,
            types = BulkImport.RecordTypes.Select(t => new
            {
                key = t.Key,
                label = t.Label,
                fields = t.Fields.Where(f => !f.Hidden).Select(f => new { key = f.Key, label = f.Label, help = f.Help }),
            }),
            mappings = db is null ? [] : await ReadMappingsAsync(db, ct),
            batches = db is null ? [] : await db.BulkImportBatches.AsNoTracking().OrderByDescending(b => b.AppliedAt).Take(50)
                .Select(b => new
                {
                    b.Id, b.RecordType, b.FileName, b.CreatedCount, b.UpdatedCount, b.SkippedCount, b.AppliedAt, b.UndoneAt,
                    appliedBy = db.Users.Where(u => u.Id == b.ActorUserId).Select(u => u.FullName).FirstOrDefault(),
                }).ToListAsync(ct),
        });
    }

    [HttpPost("preview")]
    [RequestSizeLimit(BulkImport.MaxFileBytes + 100_000)]
    public Task<IActionResult> Preview(IFormFile? file, [FromForm] string? recordType, [FromForm] string? mapping, CancellationToken ct)
        => RunAsync(file, recordType, mapping, apply: false, ct);

    [HttpPost("apply")]
    [RequestSizeLimit(BulkImport.MaxFileBytes + 100_000)]
    public Task<IActionResult> Apply(IFormFile? file, [FromForm] string? recordType, [FromForm] string? mapping, CancellationToken ct)
        => RunAsync(file, recordType, mapping, apply: true, ct);

    private async Task<IActionResult> RunAsync(IFormFile? file, string? recordType, string? mappingJson, bool apply, CancellationToken ct)
    {
        var db = Db;
        if (db is null) return NoDatabase();
        if (BulkImport.FindType(recordType) is not { } type) return BadRequest(new { error = "Choose what the file holds: customers, contacts, consultancy projects or tasks, renewals or customer products." });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Choose a file." });
        if (file.Length > BulkImport.MaxFileBytes) return BadRequest(new { error = $"The file must be {BulkImport.MaxFileBytes / 1_000_000} MB or smaller." });
        var fileName = Path.GetFileName(file.FileName ?? "");

        BulkImport.Sheet sheet;
        try
        {
            // OpenXml needs to seek, and the size is already capped
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            sheet = BulkImport.Read(buffer, fileName);
        }
        catch (BulkImport.ImportFileException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        Dictionary<string, string> mapping;
        try
        {
            mapping = string.IsNullOrWhiteSpace(mappingJson)
                ? BulkImport.AutoMap(type, sheet.Headers)
                : JsonSerializer.Deserialize<Dictionary<string, string>>(mappingJson) ?? [];
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "The column mapping isn't readable." });
        }
        if (BulkImport.CheckMapping(type, sheet.Headers, mapping) is { } mappingError)
        {
            // A dry run still answers with the columns, so the page can show them to be mapped
            return apply ? UnprocessableEntity(new { error = mappingError }) : Ok(new { headers = sheet.Headers, mapping, mappingError });
        }

        // Projects and tasks are checked and saved in one transaction, with their projects held (SowRules)
        if (apply && type.Key is "consultancy" or "tasks") return await SowRules.InTransactionAsync(db, PlanAndSaveAsync, ct);
        return await PlanAndSaveAsync();

        async Task<IActionResult> PlanAndSaveAsync()
        {
            var now = BulkImport.Now();
            var plan = await BulkImport.PlanAsync(db, type, sheet, mapping, ActorId, now, ct);
            var counts = new { create = plan.Count("create"), update = plan.Count("update"), skip = plan.Count("skip"), error = plan.Count("error") };
            if (!apply) return Ok(new { headers = sheet.Headers, mapping, counts, rows = plan.Rows, newListValues = plan.NewListValues });
            if (plan.HasErrors)
                return UnprocessableEntity(new { error = "Nothing was imported. Fix the rows with errors and try again.", headers = sheet.Headers, mapping, counts, rows = plan.Rows });
            if (plan.Changes.Count == 0) return BadRequest(new { error = "Nothing to import: every row matches what is saved." });

            var batch = new PlatformBulkImportBatch
            {
                Id = Guid.NewGuid(),
                RecordType = type.Key,
                FileName = fileName.Length > 255 ? fileName[..255] : fileName,
                ActorUserId = ActorId,
                CreatedCount = counts.create,
                UpdatedCount = counts.update,
                SkippedCount = counts.skip,
                ChangesJson = JsonSerializer.Serialize(plan.Changes, BulkImport.Json),
                AppliedAt = now,
            };
            db.BulkImportBatches.Add(batch);
            db.AuditLogs.Add(Audit("BulkImportApplied", batch.Id, new { batch.RecordType, batch.FileName, counts.create, counts.update, counts.skip, newListValues = plan.NewListValues }, now));
            await SaveAsync(db, plan.Later, plan.Platforms, now, ct);
            if (plan.NewListValues.Count > 0 && services.GetService<DemoDatabase>() is { } demoDb)
            {
                await using var demo = demoDb.Open();
                await DemoReferenceMirror.SyncAsync(db, demo, ct);   // demo records can then hold the new values too
            }
            return Ok(new { batchId = batch.Id, counts, newListValues = plan.NewListValues });
        }
    }

    /// <summary>
    /// One transaction: the rows and their batch are written together or not at all. New customer profiles go in a second
    /// statement, after the accounts they belong to: no EF relationship orders those inserts (see CreateAccountAsync). The
    /// customers' other platforms go last, once the database has copied the main ones (db/161).
    /// </summary>
    private static async Task SaveAsync(SamSyncDbContext db, IReadOnlyList<object> later, IReadOnlyList<BulkImport.PlatformRows> platforms,
        DateTimeOffset now, CancellationToken ct)
    {
        async Task SavePlatformsAsync(bool accept)
        {
            if (platforms.Count == 0) return;
            foreach (var p in platforms) await AccountPlatformRows.SetExtrasAsync(db, p.AccountId, p.Extras, now, ct);
            await db.SaveChangesAsync(accept, ct);
        }

        if ((later.Count == 0 && platforms.Count == 0) || !db.Database.IsRelational())
        {
            await db.SaveChangesAsync(ct);
            if (later.Count > 0)
            {
                db.AddRange(later);
                await db.SaveChangesAsync(ct);
            }
            await SavePlatformsAsync(true);
            return;
        }
        // Changes are accepted only after the commit, so a retry after a dropped connection saves them all again
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            foreach (var item in later) db.Entry(item).State = EntityState.Detached;
            foreach (var row in db.ChangeTracker.Entries<SamAccountPlatform>().ToList()) row.State = EntityState.Detached;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
            var first = db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged).Select(e => (Entry: e, e.State)).ToList();
            first.ForEach(x => x.Entry.State = EntityState.Unchanged);
            try
            {
                db.AddRange(later);
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
                foreach (var item in later) db.Entry(item).State = EntityState.Unchanged;
                await SavePlatformsAsync(false);
                await tx.CommitAsync(ct);
            }
            catch
            {
                first.ForEach(x => x.Entry.State = x.State);
                throw;
            }
        });
        db.ChangeTracker.AcceptAllChanges();
    }

    [HttpPost("batches/{id:guid}/undo")]
    public async Task<IActionResult> Undo(Guid id, CancellationToken ct)
    {
        var db = Db;
        if (db is null) return NoDatabase();
        var batch = await db.BulkImportBatches.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (batch is null) return NotFound(new { error = "Import not found." });
        if (batch.UndoneAt is not null) return Conflict(new { error = "This import was already undone." });
        var type = BulkImport.FindType(batch.RecordType)!;
        var changes = JsonSerializer.Deserialize<List<BulkImport.BatchChange>>(batch.ChangesJson, BulkImport.Json) ?? [];

        var now = BulkImport.Now();
        var (conflicts, platforms) = await BulkImport.UndoAsync(db, type, changes, ActorId, now, ct);
        if (conflicts.Count > 0)
            return Conflict(new
            {
                error = $"Not undone, because {conflicts.Count} record(s) changed since the import: {string.Join("; ", conflicts.Take(20))}{(conflicts.Count > 20 ? "; ..." : "")}.",
                conflicts,
            });

        batch.UndoneAt = now;
        batch.UndoneByUserId = ActorId;
        db.AuditLogs.Add(Audit("BulkImportUndone", batch.Id, new { batch.RecordType, batch.FileName, records = changes.Count }, now));
        await SaveAsync(db, [], platforms, now, ct);
        return Ok(new { undoneAt = now, records = changes.Count });
    }

    [HttpPut("mappings")]
    public async Task<IActionResult> SaveMapping([FromBody] MappingPayload payload, CancellationToken ct)
    {
        var db = Db;
        if (db is null) return NoDatabase();
        var type = BulkImport.FindType(payload.RecordType);
        var name = payload.Name?.Trim() ?? "";
        if (type is null || name.Length is 0 or > 100 || payload.Mapping is not { Count: > 0 and <= 100 } mapping)
            return BadRequest(new { error = "A mapping needs a record type, a name of up to 100 characters and at least one column." });
        if (mapping.Any(m => m.Key.Length > 200 || !type.Fields.Any(f => f.Key == m.Value && !f.Hidden)))
            return BadRequest(new { error = "The mapping names a field that doesn't exist." });
        return Ok(new { mappings = await WriteMappingsAsync(db, all => (all.TryGetValue(type.Key, out var m) ? m : all[type.Key] = [])[name] = mapping, ct) });
    }

    [HttpDelete("mappings/{recordType}/{name}")]
    public async Task<IActionResult> DeleteMapping(string recordType, string name, CancellationToken ct)
    {
        var db = Db;
        if (db is null) return NoDatabase();
        return Ok(new { mappings = await WriteMappingsAsync(db, all => all.GetValueOrDefault(recordType)?.Remove(name), ct) });
    }

    private static async Task<Dictionary<string, Dictionary<string, Dictionary<string, string>>>> ReadMappingsAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var row = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == BulkImport.MappingsSettingKey, ct);
        return row is null ? [] : JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(row.Value) ?? [];
    }

    private async Task<Dictionary<string, Dictionary<string, Dictionary<string, string>>>> WriteMappingsAsync(
        SamSyncDbContext db, Action<Dictionary<string, Dictionary<string, Dictionary<string, string>>>> change, CancellationToken ct)
    {
        var all = await ReadMappingsAsync(db, ct);
        change(all);
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == BulkImport.MappingsSettingKey, ct);
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = BulkImport.MappingsSettingKey });
        row.Value = JsonSerializer.Serialize(all);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = ActorId;
        await db.SaveChangesAsync(ct);
        return all;
    }

    private SharedAuditLog Audit(string action, Guid batchId, object diff, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ActorUserId = ActorId,
        SourceApp = "admin",
        Action = action,
        EntitySchema = "platform",
        EntityTable = "bulk_import_batches",
        EntityId = batchId,
        DiffJson = JsonSerializer.Serialize(diff),
        OccurredAt = now,
    };
}
