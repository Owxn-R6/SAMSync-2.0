using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #580: the Retention settings card (one switch and period per data set, all off to start with, in shared.app_settings),
/// its Preview (how many records the nightly job would change, changing nothing), and the staff user's Export and Anonymise now.
/// Admins only. Every change is audited with the reason, never the person's details.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class RetentionController(IServiceProvider services) : ControllerBase
{
    public sealed record SettingsPayload(Dictionary<string, RetentionRule>? Rules);
    public sealed record ReasonPayload(string? Reason);

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private Guid? CurrentAdminId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    [HttpGet("retention")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (Db is not { } db) return Ok(new { available = false });
        var rules = await Retention.LoadSettingsAsync(db, ct);
        return Ok(new
        {
            available = true,
            minDays = Retention.MinDays,
            maxDays = Retention.MaxDays,
            dataSets = Retention.DataSets.Select(d => new { d.Key, d.Label, d.Action, d.DefaultDays, rules[d.Key].Enabled, rules[d.Key].Days }),
        });
    }

    [HttpPut("retention")]
    public async Task<IActionResult> Set([FromBody] SettingsPayload payload, CancellationToken ct)
    {
        if (Retention.Validate(payload.Rules) is { } error) return BadRequest(new { error });
        if (Db is not { } db) return Conflict(new { error = "Retention settings need the PostgreSQL database." });
        var now = DateTimeOffset.UtcNow;
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == Retention.SettingsKey, ct);
        var before = row?.Value;
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = Retention.SettingsKey });
        row.Value = JsonSerializer.Serialize(Retention.DataSets.ToDictionary(d => d.Key, d => payload.Rules![d.Key]), JsonSerializerOptions.Web);
        row.UpdatedAt = now;
        row.UpdatedByUserId = CurrentAdminId;
        db.AuditLogs.Add(Audit("RetentionSettingsChanged", "app_settings", null, new { from = before, to = row.Value }, now));
        await db.SaveChangesAsync(ct);
        return await Get(ct);
    }

    /// <summary>What the nightly job would change today on each database, for every data set whether switched on or not.</summary>
    [HttpPost("retention/preview")]
    public async Task<IActionResult> Preview(CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "The preview needs the PostgreSQL database." });
        var rules = await Retention.LoadSettingsAsync(db, ct);
        var now = DateTimeOffset.UtcNow;
        var live = await Retention.RunAsync(db, rules, dryRun: true, now, ct);
        Dictionary<string, int>? demo = null;
        if (services.GetService<DemoDatabase>() is { } demoDb)
        {
            await using var d = demoDb.Open();
            demo = await Retention.RunAsync(d, rules, dryRun: true, now, ct);
        }
        return Ok(new { live, demo });
    }

    [HttpPost("users/{id:guid}/export")]
    [LiveDataOnly]
    public async Task<IActionResult> ExportUser(Guid id, [FromBody] ReasonPayload payload, CancellationToken ct)
    {
        if (Reason(payload) is not { } reason) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        if (Db is not { } db) return Conflict(new { error = "This needs the PostgreSQL database." });
        if (await Retention.ExportUserAsync(db, id, ct) is not { } json) return NotFound(new { error = "User not found." });
        db.AuditLogs.Add(Audit("PersonalDataExported", "users", id, new { reason }, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(ct);
        return File(Encoding.UTF8.GetBytes(json), "application/json", $"staff-user-{id}.json");
    }

    /// <summary>Removes a staff user's personal details and sign-in. Never yourself, and never the last active Admin.</summary>
    [HttpPost("users/{id:guid}/anonymise")]
    public async Task<IActionResult> AnonymiseUser(Guid id, [FromBody] ReasonPayload payload, CancellationToken ct)
    {
        if (Reason(payload) is not { } reason) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        if (id == CurrentAdminId) return BadRequest(new { error = "You can't anonymise yourself." });
        if (Db is not { } db) return Conflict(new { error = "This needs the PostgreSQL database." });
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound(new { error = "User not found." });
        if (user.IsActive && user.AppRole == "Admin" && !await db.Users.AnyAsync(u => u.Id != id && u.IsActive && u.AppRole == "Admin", ct))
            return Conflict(new { error = "This is the last active Admin. Make someone else an Admin first." });

        var signatureFiles = await Retention.SignatureFilesAsync(db, [id], ct);
        await Retention.AnonymiseUsersAsync(db, [id], ct);
        var signatureFilesDeleted = await DeleteSignatureFilesAsync(id, signatureFiles, ct);
        // After, so the anonymiser's clearing of this user's audit details doesn't take the reason with it
        db.AuditLogs.Add(Audit("UserAnonymised", "users", id, new { reason, signatureFilesDeleted }, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(ct);
        return Ok(new { anonymised = true, id });
    }

    /// <summary>Best effort: the person is already anonymised, so a file storage won't delete is logged (never its address) and left.</summary>
    private async Task<int> DeleteSignatureFilesAsync(Guid userId, string[] files, CancellationToken ct)
    {
        if (files.Length == 0 || services.GetService<IDocumentBlobStore>() is not { } store) return 0;
        var deleted = 0;
        foreach (var file in files)
        {
            try
            {
                if (await store.DeletePdfAsync(file, ct)) deleted++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                services.GetService<ILogger<RetentionController>>()?.LogWarning(ex, "Couldn't delete the signature file of anonymised user {UserId}.", userId);
            }
        }
        return deleted;
    }

    private static string? Reason(ReasonPayload? p) => p?.Reason?.Trim() is { Length: > 0 and <= 500 } r ? r : null;

    private SharedAuditLog Audit(string action, string table, Guid? entityId, object diff, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ActorUserId = CurrentAdminId,
        SourceApp = "admin",
        Action = action,
        EntitySchema = "shared",
        EntityTable = table,
        EntityId = entityId,
        DiffJson = JsonSerializer.Serialize(diff, JsonSerializerOptions.Web),
        OccurredAt = now,
    };
}
