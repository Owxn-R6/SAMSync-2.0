using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #137: an optional review step for documents. The author submits the latest generated version; a Lead or
/// Admin who neither created nor submitted the document approves it, which freezes exactly that version as the
/// signed-off revision, or returns it with notes. Documents that never enter review work as before.
/// </summary>
[ApiController]
[Route("api/documents/{id}")]
[Authorize]
public sealed class DocumentReviewController(IServiceProvider services) : ControllerBase
{
    public const string InReview = "In review";
    public const string ChangesRequested = "Changes requested";
    public const string Approved = "Approved";

    public sealed record ReviewNotePayload(string? Note);

    [HttpPost("review/submit")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<IActionResult> Submit(string id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ReviewNotePayload? payload, CancellationToken ct)
    {
        var (db, doc, actor, problem) = await LoadAsync(id, ct);
        if (problem is not null) return problem;
        if (doc!.FrozenSnapshotId is not null) return Conflict(new { error = "The document is frozen. Create a new revision before submitting it for review." });
        if (doc.ReviewStatus == InReview) return Conflict(new { error = "The document is already with a reviewer." });

        // The reviewer signs off a generated version, so it must hold the latest changes.
        var latest = await db!.DocumentSnapshots.AsNoTracking()
            .Where(s => s.SourceApp == "samsync" && s.DocumentId == doc.Id)
            .OrderByDescending(s => s.VersionNumber)
            .FirstOrDefaultAsync(ct);
        if (latest is null || latest.CreatedAt < doc.UpdatedAt)
            return Conflict(new { error = "Generate a Draft PDF of the latest changes first, so the reviewer sees exactly what will be signed off." });

        if (await SowBlockedAsync(db, doc, latest.TemplateId, ct) is { } blocked) return Conflict(new { error = blocked });

        var now = DateTimeOffset.UtcNow;
        var from = doc.ReviewStatus;
        doc.ReviewStatus = InReview;
        doc.ReviewSnapshotId = latest.Id;
        doc.ReviewSubmittedAt = now;
        doc.ReviewSubmittedByUserId = actor?.Id;
        doc.ReviewedAt = null;
        doc.ReviewedByUserId = null;
        doc.ReviewNote = Trim(payload?.Note);
        Audit(db, doc, actor, "DocumentSubmittedForReview", new { from, to = InReview, snapshotId = latest.Id, version = latest.VersionNumber, note = doc.ReviewNote }, now);
        await db.SaveChangesAsync(ct);
        return Ok(new { status = InReview, snapshotId = latest.Id, version = latest.VersionNumber });
    }

    [HttpPost("review/approve")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<IActionResult> Approve(string id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ReviewNotePayload? payload, CancellationToken ct)
    {
        var (db, doc, actor, problem) = await LoadReviewAsync(id, ct);
        if (problem is not null) return problem;
        var snapshot = await db!.DocumentSnapshots.FirstOrDefaultAsync(s => s.Id == doc!.ReviewSnapshotId, ct);
        if (snapshot is null) return Conflict(new { error = "The submitted version no longer exists. Ask the author to submit again." });

        if (await SowBlockedAsync(db, doc!, snapshot.TemplateId, ct) is { } blocked) return Conflict(new { error = blocked });

        var now = DateTimeOffset.UtcNow;
        snapshot.IsFrozen = true;
        snapshot.Status = "Final";
        doc!.FrozenSnapshotId = snapshot.Id;
        doc.Status = "Final";
        doc.ReviewStatus = Approved;
        doc.ReviewedAt = now;
        doc.ReviewedByUserId = actor!.Id;
        doc.ReviewNote = Trim(payload?.Note);
        Audit(db, doc, actor, "DocumentApproved", new { snapshotId = snapshot.Id, version = snapshot.VersionNumber, signedOffBy = actor.FullName, note = doc.ReviewNote }, now);
        await db.SaveChangesAsync(ct);
        return Ok(new { status = Approved, snapshotId = snapshot.Id, version = snapshot.VersionNumber, reviewedBy = actor.FullName, reviewedAt = now });
    }

    [HttpPost("review/return")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<IActionResult> Return(string id, [FromBody] ReviewNotePayload payload, CancellationToken ct)
    {
        var note = Trim(payload?.Note);
        if (note is null) return BadRequest(new { error = "Say what needs to change." });
        var (db, doc, actor, problem) = await LoadReviewAsync(id, ct);
        if (problem is not null) return problem;

        var now = DateTimeOffset.UtcNow;
        doc!.ReviewStatus = ChangesRequested;
        doc.ReviewedAt = now;
        doc.ReviewedByUserId = actor!.Id;
        doc.ReviewNote = note;
        Audit(db!, doc, actor, "DocumentReturnedFromReview", new { snapshotId = doc.ReviewSnapshotId, note }, now);
        await db!.SaveChangesAsync(ct);
        return Ok(new { status = ChangesRequested });
    }

    /// <summary>Every review step for the document, newest first, from the audit log.</summary>
    [HttpGet("review/history")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> History(string id, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null || !Guid.TryParse(id, out var docId)) return NotFound();
        string[] actions = ["DocumentSubmittedForReview", "DocumentApproved", "DocumentReturnedFromReview", "DocumentRevisionUnfrozen"];
        var rows = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityTable == "documents" && a.EntityId == docId && actions.Contains(a.Action))
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => new { a.Action, a.ActorUserId, a.OccurredAt, a.DiffJson })
            .ToListAsync(ct);
        var ids = rows.Where(r => r.ActorUserId != null).Select(r => r.ActorUserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Ok(rows.Select(r => new
        {
            action = r.Action,
            by = r.ActorUserId is Guid u && names.TryGetValue(u, out var n) ? n : null,
            at = r.OccurredAt,
            note = TryNote(r.DiffJson),
        }));
    }

    /// <summary>
    /// What changed in a version compared with <paramref name="from"/> (default: the one before it): the data fields
    /// that differ, and both rendered documents so the site can show a text diff.
    /// </summary>
    [HttpGet("snapshots/{snapshotId:guid}/changes")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> Changes(string id, Guid snapshotId, [FromQuery] Guid? from, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null || !Guid.TryParse(id, out var docId)) return NotFound();
        if (!await db.Documents.AsNoTracking().AnyAsync(d => d.Id == docId && d.ArchivedAt == null, ct)) return NotFound();
        var versions = db.DocumentSnapshots.AsNoTracking().Where(s => s.SourceApp == "samsync" && s.DocumentId == docId);
        var snap = await versions.FirstOrDefaultAsync(s => s.Id == snapshotId, ct);
        if (snap is null) return NotFound();
        var other = from is Guid fromId
            ? await versions.FirstOrDefaultAsync(s => s.Id == fromId, ct)
            : await versions.Where(s => s.VersionNumber < snap.VersionNumber).OrderByDescending(s => s.VersionNumber).FirstOrDefaultAsync(ct);
        if (from is not null && other is null) return NotFound();
        var fields = other is null ? [] : SnapshotDiff.ChangedFields(other.DataSnapshotJson, snap.DataSnapshotJson, 200);
        return Ok(new ChangesResponse(snap.VersionNumber, other?.VersionNumber, fields, other?.RenderedHtml, snap.RenderedHtml));
    }

    public sealed record ChangesResponse(
        int Version, int? ComparedWith, IReadOnlyList<SnapshotDiff.Field> Fields, string? FromHtml, string ToHtml);

    private async Task<(SamSyncDbContext? Db, SamDocumentEntity? Doc, SharedUser? Actor, IActionResult? Problem)> LoadAsync(string id, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return (null, null, null, Conflict(new { error = "Document review needs the database." }));
        if (!Guid.TryParse(id, out var docId)) return (db, null, null, NotFound());
        var doc = await db.Documents.FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        if (doc is null) return (db, null, null, NotFound());
        var email = User.FindFirstValue(ClaimTypes.Email);
        var actor = string.IsNullOrWhiteSpace(email) ? null : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, ct);
        return (db, doc, actor, null);
    }

    /// <summary>Loads a document that's in review, for a Lead or Admin who isn't its author.</summary>
    private async Task<(SamSyncDbContext? Db, SamDocumentEntity? Doc, SharedUser? Actor, IActionResult? Problem)> LoadReviewAsync(string id, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.Problem is not null) return loaded;
        if (!User.IsInRole(Roles.Admin) && !User.IsInRole(Roles.Lead))
            return loaded with { Problem = StatusCode(StatusCodes.Status403Forbidden, new { error = "Only Leads and Admins can approve or return a document." }) };
        if (loaded.Actor is null)
            return loaded with { Problem = StatusCode(StatusCodes.Status403Forbidden, new { error = "Your Sync user wasn't found." }) };
        if (loaded.Doc!.ReviewStatus != InReview) return loaded with { Problem = Conflict(new { error = "The document isn't waiting for review." }) };
        if (loaded.Actor.Id == loaded.Doc.CreatedByUserId || loaded.Actor.Id == loaded.Doc.ReviewSubmittedByUserId)
            return loaded with { Problem = StatusCode(StatusCodes.Status403Forbidden, new { error = "You can't review your own document." }) };
        if (await SowApprovalPolicy.IsSowAsync(services, loaded.Doc.DocumentFormat, loaded.Doc.TemplateId, ct, loaded.Db))
        {
            var settings = await SowApprovalPolicy.ReadAsync(services, loaded.Db, ct);
            if (settings.DesignatedApproverUserIds.Count > 0 && !settings.DesignatedApproverUserIds.Contains(loaded.Actor.Id))
                return loaded with { Problem = StatusCode(StatusCodes.Status403Forbidden, new { error = SowApprovalPolicy.NotDesignatedApproverError }) };
        }
        return loaded;
    }

    private static string? Trim(string? note)
    {
        var t = note?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > 2000 ? t[..2000] : t;
    }

    private static string? TryNote(string? diffJson)
    {
        try { return JsonNode.Parse(diffJson ?? "{}")?["note"]?.GetValue<string>(); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Why this SOW can't be issued yet; null when it can, or when the document isn't a SOW.</summary>
    private async Task<string?> SowBlockedAsync(SamSyncDbContext db, SamDocumentEntity doc, Guid? templateId, CancellationToken ct)
    {
        templateId ??= doc.TemplateId;
        if (!await SowApprovalPolicy.IsSowAsync(services, doc.DocumentFormat, templateId, ct, db)) return null;

        var studio = services.GetReferenceSamSyncDb() ?? db;
        var seeded = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData();
        var template = await studio.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == templateId, ct)
            ?? seeded.Templates.FirstOrDefault(t => t.Id == templateId)
            ?? seeded.Templates.First(t => t.TemplateKey == "statement-of-work");
        var resolver = services.GetService<DocumentDataResolver>() ?? new DocumentDataResolver();
        var ctx = await resolver.ResolveAsync(db, new DocumentResolveRequest
        {
            DocumentId = doc.Id,
            AccountId = doc.AccountId,
            TemplateId = template.Id,
            SourceApp = "samsync"
        }, ct, studio);
        var schema = DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);
        var html = new DocumentHtmlRenderer(services.GetService<SupplierDetails>()).Render(schema, null, ctx).IndexHtml;
        return SowIssueCheck.Error(schema, ctx, html);
    }

    private static void Audit(SamSyncDbContext db, SamDocumentEntity doc, SharedUser? actor, string action, object diff, DateTimeOffset now)
        => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "samsync",
            EntityTable = "documents",
            EntityId = doc.Id,
            DiffJson = JsonSerializer.Serialize(diff),
            OccurredAt = now,
        });
}

/// <summary>Issue #202: shared SOW approval policy checks across generation, direct save, and review.</summary>
internal static class SowApprovalPolicy
{
    public const string DocumentType = "Statement of Work";
    public const string FinalRequiresApprovalError =
        "Statements of Work require review approval before being marked Final. Generate a Draft version and submit it for review.";
    public const string IssueByPdfError =
        "Use Generate Final PDF to issue a Statement of Work.";
    public const string NotDesignatedApproverError =
        "Only a designated Statement of Work approver can approve or return this document.";

    public static bool IsSowFormat(string? format) =>
        string.Equals(format?.Trim(), DocumentType, StringComparison.OrdinalIgnoreCase);

    public static async Task<bool> IsSowAsync(
        IServiceProvider? services,
        string? format,
        Guid? templateId,
        CancellationToken ct,
        SamSyncDbContext? fallbackDb = null)
    {
        if (IsSowFormat(format)) return true;
        if (templateId is not Guid tplId) return false;
        var tplDb = services?.GetReferenceSamSyncDb() ?? fallbackDb;
        if (tplDb is not null)
            return await tplDb.DocumentTemplates.AsNoTracking().AnyAsync(t => t.Id == tplId && t.DocumentType == DocumentType, ct);
        return DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().Templates
            .Any(t => t.Id == tplId && t.DocumentType == DocumentType);
    }

    public static async Task<SowApprovalSettings> ReadAsync(IServiceProvider? services, SamSyncDbContext? fallbackDb, CancellationToken ct)
    {
        var db = services?.GetLiveSamSyncDb() ?? fallbackDb;
        return db is not null ? await SowApprovalSettings.ReadAsync(db, ct) : new SowApprovalSettings();
    }
}

/// <summary>Issue #137: compares two snapshot data documents field by field.</summary>
public static class SnapshotDiff
{
    /// <summary>A value that differs, as JSON text; null when the path isn't in that version.</summary>
    public sealed record Field(string Path, string? Before, string? After);

    /// <summary>The JSON paths whose values differ (added, removed or changed), up to max.</summary>
    public static IReadOnlyList<Field> ChangedFields(string? beforeJson, string? afterJson, int max)
    {
        var before = Flatten(Parse(beforeJson));
        var after = Flatten(Parse(afterJson));
        return before.Keys.Union(after.Keys)
            .Where(k => !before.TryGetValue(k, out var b) || !after.TryGetValue(k, out var a) || b != a)
            .OrderBy(k => k, StringComparer.Ordinal)
            .Take(max)
            .Select(k => new Field(k, before.GetValueOrDefault(k), after.GetValueOrDefault(k)))
            .ToList();
    }

    private static JsonNode? Parse(string? json)
    {
        try { return JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch (JsonException) { return null; }
    }

    private static Dictionary<string, string> Flatten(JsonNode? node)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        void Walk(JsonNode? n, string path)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var (k, v) in o) Walk(v, path.Length == 0 ? k : $"{path}.{k}");
                    break;
                case JsonArray a:
                    for (var i = 0; i < a.Count; i++) Walk(a[i], $"{path}[{i}]");
                    if (a.Count == 0) result[path] = "[]";
                    break;
                default:
                    result[path] = n?.ToJsonString() ?? "null";
                    break;
            }
        }
        Walk(node, "");
        return result;
    }
}
