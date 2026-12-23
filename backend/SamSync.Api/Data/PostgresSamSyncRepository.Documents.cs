using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Healthcheck documents and their recommendations.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default)
    {
        var docs = await db.Documents.AsNoTracking().Where(d => d.ArchivedAt == null).ToListAsync(ct);
        var accountIds = docs.Select(d => d.AccountId).Distinct().ToList();
        var projectIds = docs.Select(d => d.ProjectId).OfType<Guid>().Distinct().ToList();
        var userIds = docs.SelectMany(d => new[] { d.ConsultantUserId, d.ReviewSubmittedByUserId, d.ReviewedByUserId })
            .OfType<Guid>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var docIds = docs.Select(d => d.Id).ToList();
        var recsByDoc = (await db.DocumentRecommendations.AsNoTracking()
                .Where(r => r.ArchivedAt == null && docIds.Contains(r.DocumentId))
                .ToListAsync(ct))
            .ToLookup(r => r.DocumentId);

        return docs.Select(d => new SamDocument
        {
            Id = d.Id.ToString(),
            DocumentName = d.DocumentName,
            AccountId = d.AccountId.ToString(),
            AccountName = accounts.TryGetValue(d.AccountId, out var an) ? an : string.Empty,
            ProjectId = d.ProjectId?.ToString(),
            ProjectName = d.ProjectId is Guid pid && projects.TryGetValue(pid, out var pn) ? pn : string.Empty,
            Consultant = d.ConsultantUserId is Guid cid && users.TryGetValue(cid, out var cn) ? cn : string.Empty,
            DocumentDate = d.DocumentDate.ToString("yyyy-MM-dd"),
            Status = d.Status,
            Format = d.DocumentFormat,
            DaysInBusinessHours = d.InHoursDays,
            DaysOutOfHours = d.OutOfHoursDays,
            PortalUrl = d.PortalUrl ?? string.Empty,
            PortalAuthMethod = d.PortalAuthMethod ?? "SSO",
            InventoriedDevices = d.InventoriedDevices,
            CompliantApplications = d.CompliantApplications,
            TemplateId = d.TemplateId,
            CustomFieldsJson = string.IsNullOrWhiteSpace(d.CustomFieldsJson) ? "{}" : d.CustomFieldsJson,
            FrozenSnapshotId = d.FrozenSnapshotId,
            Review = d.ReviewStatus is null ? null : new DocumentReview
            {
                Status = d.ReviewStatus,
                SubmittedByUserId = d.ReviewSubmittedByUserId,
                SubmittedBy = d.ReviewSubmittedByUserId is Guid sb && users.TryGetValue(sb, out var sbn) ? sbn : null,
                SubmittedAt = d.ReviewSubmittedAt?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                ReviewedBy = d.ReviewedByUserId is Guid rb && users.TryGetValue(rb, out var rbn) ? rbn : null,
                ReviewedAt = d.ReviewedAt?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                Note = d.ReviewNote,
                SnapshotId = d.ReviewSnapshotId,
            },
            Sections = DeserializeObject<DocumentSections>(d.SectionFlagsJson) ?? new DocumentSections(),
            Content = DocumentContentMapper.ToContent(d, recsByDoc[d.Id])
        }).ToList();
    }

    public async Task<SamDocument> CreateDocumentAsync(SamDocument doc, string actorEmail, CancellationToken ct = default)
    {
        DocumentContentMapper.NormalizeAliases(doc);
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(doc.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid accountId;
        if (Guid.TryParse(doc.AccountId, out var aid))
        {
            accountId = aid;
        }
        else
        {
            var matchedAccount = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.ArchivedAt == null && a.Name == doc.AccountName, ct);
            accountId = matchedAccount?.Id ?? throw new InvalidOperationException("No account matches the document."); // issue #410
        }

        Guid? projectId = Guid.TryParse(doc.ProjectId, out var parsedProjId) ? parsedProjId : null;
        if (!projectId.HasValue && !string.IsNullOrWhiteSpace(doc.ProjectName))
        {
            var proj = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ArchivedAt == null && p.ProjectName == doc.ProjectName, ct);
            projectId = proj?.Id;
        }

        Guid? consultantId = actor?.Id;
        if (!string.IsNullOrWhiteSpace(doc.Consultant))
        {
            var con = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == doc.Consultant || u.Email == doc.Consultant), ct);
            if (con is not null) consultantId = con.Id;
        }

        var customFieldsJson = string.IsNullOrWhiteSpace(doc.CustomFieldsJson) ? "{}" : doc.CustomFieldsJson;

        var entity = new SamDocumentEntity
        {
            Id = id,
            AccountId = accountId,
            ProjectId = projectId,
            ConsultantUserId = consultantId,
            DocumentName = doc.DocumentName,
            DocumentDate = DateOnly.TryParse(doc.DocumentDate, out var dd) ? dd : DateOnly.FromDateTime(DateTime.UtcNow),
            Status = string.IsNullOrWhiteSpace(doc.Status) ? "Draft" : doc.Status,
            DocumentFormat = string.IsNullOrWhiteSpace(doc.Format) ? "Classic Snow Healthcheck" : doc.Format,
            InHoursDays = doc.DaysInBusinessHours,
            OutOfHoursDays = doc.DaysOutOfHours,
            PortalUrl = string.IsNullOrWhiteSpace(doc.PortalUrl) ? null : doc.PortalUrl,
            PortalAuthMethod = string.IsNullOrWhiteSpace(doc.PortalAuthMethod) ? "SSO" : doc.PortalAuthMethod,
            InventoriedDevices = doc.InventoriedDevices,
            CompliantApplications = doc.CompliantApplications,
            SectionFlagsJson = JsonSerializer.Serialize(doc.Sections ?? new DocumentSections(), JsonOptions),
            TemplateId = doc.TemplateId,
            CustomFieldsJson = customFieldsJson,
            FrozenSnapshotId = null,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        DocumentContentMapper.ApplyToEntity(doc, entity);
        db.Documents.Add(entity);
        var createdRecs = ReplaceRecommendations(id, DocumentContentMapper.ReadRecommendations(doc) ?? [], [], actor?.Id, now);
        AddAuditLog(actor?.Id, actorEmail, "DocumentCreated", "samsync", "documents", id, new { doc.DocumentName, doc.Status, doc.TemplateId }, now);
        await db.SaveChangesAsync(ct);

        doc.Id = id.ToString();
        doc.AccountId = accountId.ToString();
        doc.ProjectId = projectId?.ToString();
        doc.CustomFieldsJson = customFieldsJson;
        doc.FrozenSnapshotId = null;
        doc.Content = DocumentContentMapper.ToContent(entity, createdRecs);
        return doc;
    }

    public async Task<DocumentUpdateResult> UpdateDocumentAsync(string id, SamDocument updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var docId)) return new DocumentUpdateResult(DocumentMutationStatus.NotFound);
        var entity = await db.Documents.FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        if (entity is null) return new DocumentUpdateResult(DocumentMutationStatus.NotFound);

        if (entity.FrozenSnapshotId is not null)
        {
            return new DocumentUpdateResult(DocumentMutationStatus.FrozenConflict, null, entity.FrozenSnapshotId);
        }
        if (entity.ReviewStatus == "In review") return new DocumentUpdateResult(DocumentMutationStatus.InReview);

        DocumentContentMapper.NormalizeAliases(updated);
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        if (Guid.TryParse(updated.AccountId, out var aid)) entity.AccountId = aid;
        if (Guid.TryParse(updated.ProjectId, out var pid)) entity.ProjectId = pid;
        if (!string.IsNullOrWhiteSpace(updated.Consultant))
        {
            var con = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == updated.Consultant || u.Email == updated.Consultant), ct);
            if (con is not null) entity.ConsultantUserId = con.Id;
        }

        entity.DocumentName = updated.DocumentName;
        if (DateOnly.TryParse(updated.DocumentDate, out var dd)) entity.DocumentDate = dd;
        entity.Status = string.IsNullOrWhiteSpace(updated.Status) ? entity.Status : updated.Status;
        entity.DocumentFormat = string.IsNullOrWhiteSpace(updated.Format) ? entity.DocumentFormat : updated.Format;
        entity.InHoursDays = updated.DaysInBusinessHours;
        entity.OutOfHoursDays = updated.DaysOutOfHours;
        entity.PortalUrl = string.IsNullOrWhiteSpace(updated.PortalUrl) ? null : updated.PortalUrl;
        entity.PortalAuthMethod = string.IsNullOrWhiteSpace(updated.PortalAuthMethod) ? entity.PortalAuthMethod : updated.PortalAuthMethod;
        entity.InventoriedDevices = updated.InventoriedDevices;
        entity.CompliantApplications = updated.CompliantApplications;
        entity.SectionFlagsJson = JsonSerializer.Serialize(updated.Sections ?? new DocumentSections(), JsonOptions);
        if (updated.TemplateId.HasValue)
        {
            entity.TemplateId = updated.TemplateId.Value;
        }
        if (!string.IsNullOrWhiteSpace(updated.CustomFieldsJson))
        {
            entity.CustomFieldsJson = updated.CustomFieldsJson;
        }
        DocumentContentMapper.ApplyToEntity(updated, entity);

        var existingRecs = await db.DocumentRecommendations
            .Where(r => r.DocumentId == entity.Id && r.ArchivedAt == null)
            .ToListAsync(ct);
        var incomingRecs = DocumentContentMapper.ReadRecommendations(updated);
        var currentRecs = incomingRecs is null
            ? existingRecs
            : ReplaceRecommendations(entity.Id, incomingRecs, existingRecs, actor?.Id, now);

        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        AddAuditLog(actor?.Id, actorEmail, "DocumentUpdated", "samsync", "documents", entity.Id, new { entity.DocumentName, entity.Status, entity.TemplateId }, now);
        await db.SaveChangesAsync(ct);

        updated.Id = id;
        updated.AccountId = entity.AccountId.ToString();
        updated.ProjectId = entity.ProjectId?.ToString();
        updated.TemplateId = entity.TemplateId;
        updated.CustomFieldsJson = entity.CustomFieldsJson;
        updated.FrozenSnapshotId = entity.FrozenSnapshotId;
        updated.InventoriedDevices = entity.InventoriedDevices;
        updated.PortalUrl = entity.PortalUrl ?? string.Empty;
        updated.Content = DocumentContentMapper.ToContent(entity, currentRecs);
        return new DocumentUpdateResult(DocumentMutationStatus.Success, updated);
    }

    /// <summary>
    /// Archives the document's current healthcheck advice and adds the incoming items in order.
    /// The generator reads these rows for the Recommendations section of the PDF.
    /// </summary>
    private List<SamDocumentRecommendation> ReplaceRecommendations(
        Guid documentId,
        List<RecommendationInput> incoming,
        List<SamDocumentRecommendation> existing,
        Guid? actorId,
        DateTimeOffset now)
    {
        foreach (var old in existing)
        {
            old.ArchivedAt = now;
            old.UpdatedAt = now;
            old.UpdatedByUserId = actorId;
        }

        var added = incoming.Select((r, i) => new SamDocumentRecommendation
        {
            Id = Guid.NewGuid(),
            DocumentId = documentId,
            Severity = r.Severity,
            Title = r.Title,
            Comment = r.Comment,
            SortOrder = i,
            CreatedAt = now,
            CreatedByUserId = actorId,
            UpdatedAt = now,
            UpdatedByUserId = actorId
        }).ToList();

        db.DocumentRecommendations.AddRange(added);
        return added;
    }

    public async Task<DocumentMutationStatus> DeleteDocumentAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var docId)) return DocumentMutationStatus.NotFound;
        var entity = await db.Documents.FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        if (entity is null) return DocumentMutationStatus.NotFound;

        if (entity.FrozenSnapshotId is not null)
        {
            return DocumentMutationStatus.FrozenConflict;
        }
        if (await db.DocumentSnapshots.AnyAsync(s => s.DocumentId == docId && s.IsFrozen, ct))
        {
            return DocumentMutationStatus.Issued;
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "DocumentDeleted", "samsync", "documents", entity.Id, new { entity.DocumentName }, now);

        await db.SaveChangesAsync(ct);
        return DocumentMutationStatus.Success;
    }
}
