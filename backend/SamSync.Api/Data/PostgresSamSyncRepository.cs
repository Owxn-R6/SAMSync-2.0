using SamSyncOrbit.SharedData.Auth;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Data;

public sealed partial class PostgresSamSyncRepository(
    PlatformDbContext db,
    IMessageBus bus,
    IOutboundSyncDispatcher? outboundDispatcher = null,
    [FromKeyedServices(DataModes.LiveDbKey)] PlatformDbContext? liveDb = null,
    ActiveDataMode? dataMode = null) : ISamSyncRepository
{
    // Issue #319: catalog, lookups, page overrides and ServiceNow codes; live even in demo mode.
    private PlatformDbContext refDb => db.ReferenceDb(liveDb, dataMode);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<(string DataMode, bool DbConnected)> GetHealthAsync(CancellationToken ct = default)
    {
        var connected = await db.Database.CanConnectAsync(ct);
        return ("PostgreSQL", connected);
    }

    public async Task<IReadOnlyList<ConsultancyProject>> GetProjectsAsync(CancellationToken ct = default)
    {
        var projects = await db.ConsultancyProjects.AsNoTracking()
            .Where(p => p.ArchivedAt == null)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return projects.Select(p => new ConsultancyProject
        {
            Id = p.Id.ToString(),
            ProjectName = p.ProjectName,
            AccountId = p.AccountId.ToString(),
            AccountName = accounts.TryGetValue(p.AccountId, out var an) ? an : string.Empty,
            Consultant = p.ConsultantUserId is Guid cu && users.TryGetValue(cu, out var cn) ? cn : string.Empty,
            Status = p.StatusCode,
            WorkType = p.WorkTypeCode,
            EstimatedHours = p.EstimatedHours,
            Chargeable = p.IsChargeable,
            Invoiced = p.IsInvoiced,
            Revenue = p.Revenue,
            GrossProfit = p.GrossProfit,
            OrderReference = p.OrderRef ?? string.Empty,
            PurchaseOrderReference = p.PoRef ?? string.Empty,
            StatementOfWorkName = p.SowName ?? string.Empty,
            BookedDate = p.BookedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
            Description = p.Description ?? string.Empty
        }).ToList();
    }

    public async Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(project.Id, out var parsed) ? parsed : Guid.NewGuid();
        var accountId = Guid.TryParse(project.AccountId, out var aid)
            ? aid
            : await db.Accounts.Select(a => a.Id).FirstAsync(ct);
        var now = DateTimeOffset.UtcNow;

        var entity = new SamConsultancyProject
        {
            Id = id,
            AccountId = accountId,
            ConsultantUserId = actor?.Id,
            ProjectName = project.ProjectName,
            StatusCode = string.IsNullOrWhiteSpace(project.Status) ? "New" : project.Status,
            WorkTypeCode = string.IsNullOrWhiteSpace(project.WorkType) ? "Healthcheck" : project.WorkType,
            EstimatedHours = project.EstimatedHours,
            IsChargeable = project.Chargeable,
            IsInvoiced = project.Invoiced,
            Revenue = project.Revenue,
            GrossProfit = project.GrossProfit,
            OrderRef = project.OrderReference,
            PoRef = project.PurchaseOrderReference,
            SowName = project.StatementOfWorkName,
            BookedAt = DateTimeOffset.TryParse(project.BookedDate, out var bd) ? bd.ToUniversalTime() : null,
            Description = project.Description,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.ConsultancyProjects.Add(entity);
        // Issue #28: publishing saves, so the change and its outbox event are written together
        await bus.PublishAsync("samsync", "samsync.consultancy.project_created", new
        {
            projectId = id,
            projectName = project.ProjectName,
            recipientUserId = actor?.Id,
            title = "Consultancy Project Created",
            message = $"Project '{project.ProjectName}' was created.",
            deepLinkUrl = $"/consultancy/{id}"
        }, ct: ct);
        await db.SaveChangesAsync(ct);

        project.Id = id.ToString();
        project.AccountId = accountId.ToString();
        return project;
    }

    public async Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var projectId)) return null;
        var entity = await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId && p.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        entity.ProjectName = updated.ProjectName;
        entity.StatusCode = updated.Status;
        entity.WorkTypeCode = updated.WorkType;
        entity.EstimatedHours = updated.EstimatedHours;
        entity.IsChargeable = updated.Chargeable;
        entity.IsInvoiced = updated.Invoiced;
        entity.Revenue = updated.Revenue;
        entity.GrossProfit = updated.GrossProfit;
        entity.OrderRef = updated.OrderReference;
        entity.PoRef = updated.PurchaseOrderReference;
        entity.SowName = updated.StatementOfWorkName;
        entity.BookedAt = DateTimeOffset.TryParse(updated.BookedDate, out var bd) ? bd.ToUniversalTime() : entity.BookedAt;
        entity.Description = updated.Description;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.UpdatedByUserId = actor?.Id;

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        return updated;
    }

    public async Task<bool> DeleteProjectAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var projectId)) return false;
        var entity = await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId && p.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "ConsultancyProjectDeleted", "samsync", "consultancy_projects", entity.Id, new { entity.ProjectName }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default)
    {
        var tasks = await db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null).ToListAsync(ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return tasks.Select(t => new ConsultancyTask
        {
            Id = t.Id.ToString(),
            ProjectId = t.ProjectId?.ToString() ?? string.Empty,
            ProjectName = t.ProjectId is Guid pid && projects.TryGetValue(pid, out var pn) ? pn : string.Empty,
            TaskName = t.TaskName,
            Status = t.StatusCode,
            EstimatedHours = t.EstimatedHours,
            BookedDate = t.BookedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
            AssignedTo = t.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : string.Empty
        }).ToList();
    }

    public async Task<ConsultancyTask> CreateTaskAsync(ConsultancyTask task, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(task.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid? projectId = Guid.TryParse(task.ProjectId, out var pid) ? pid : null;
        if (!projectId.HasValue && !string.IsNullOrWhiteSpace(task.ProjectName))
        {
            var matchedProj = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ArchivedAt == null && p.ProjectName == task.ProjectName, ct);
            projectId = matchedProj?.Id;
        }

        Guid? assignedUserId = null;
        if (!string.IsNullOrWhiteSpace(task.AssignedTo))
        {
            var assignee = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == task.AssignedTo || u.Email == task.AssignedTo), ct);
            assignedUserId = assignee?.Id;
        }

        var entity = new SamConsultancyTask
        {
            Id = id,
            ProjectId = projectId,
            AssignedUserId = assignedUserId,
            TaskName = task.TaskName,
            StatusCode = string.IsNullOrWhiteSpace(task.Status) ? "New" : task.Status,
            EstimatedHours = task.EstimatedHours,
            BookedAt = DateTimeOffset.TryParse(task.BookedDate, out var bd) ? bd.ToUniversalTime() : null,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.ConsultancyTasks.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "TaskCreated", "samsync", "consultancy_tasks", id, new { task.TaskName, task.Status }, now);
        await db.SaveChangesAsync(ct);

        task.Id = id.ToString();
        task.ProjectId = projectId?.ToString() ?? string.Empty;
        return task;
    }

    public async Task<ConsultancyTask?> UpdateTaskAsync(string id, ConsultancyTask updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var taskId)) return null;
        var entity = await db.ConsultancyTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        if (Guid.TryParse(updated.ProjectId, out var pid))
        {
            entity.ProjectId = pid;
        }
        if (!string.IsNullOrWhiteSpace(updated.AssignedTo))
        {
            var assignee = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == updated.AssignedTo || u.Email == updated.AssignedTo), ct);
            if (assignee is not null) entity.AssignedUserId = assignee.Id;
        }

        entity.TaskName = updated.TaskName;
        entity.StatusCode = string.IsNullOrWhiteSpace(updated.Status) ? entity.StatusCode : updated.Status;
        entity.EstimatedHours = updated.EstimatedHours;
        if (DateTimeOffset.TryParse(updated.BookedDate, out var bd)) entity.BookedAt = bd.ToUniversalTime();
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        AddAuditLog(actor?.Id, actorEmail, "TaskUpdated", "samsync", "consultancy_tasks", entity.Id, new { entity.TaskName, entity.StatusCode }, now);
        await db.SaveChangesAsync(ct);

        updated.Id = id;
        updated.ProjectId = entity.ProjectId?.ToString() ?? string.Empty;
        return updated;
    }

    public async Task<bool> DeleteTaskAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var taskId)) return false;
        var entity = await db.ConsultancyTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "TaskDeleted", "samsync", "consultancy_tasks", entity.Id, new { entity.TaskName }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default)
    {
        var docs = await db.Documents.AsNoTracking().Where(d => d.ArchivedAt == null).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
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
            accountId = matchedAccount?.Id ?? await db.Accounts.Where(a => a.ArchivedAt == null).Select(a => a.Id).FirstAsync(ct);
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

    public async Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default)
    {
        var servers = await db.MasterServers.AsNoTracking().Where(s => s.ArchivedAt == null).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        return servers.Select(s => new MasterServer
        {
            Id = s.Id.ToString(),
            ServerName = s.ServerName,
            AccountId = s.AccountId?.ToString() ?? string.Empty,
            AccountName = s.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : string.Empty,
            Owner = s.ServerOwner,
            Purpose = s.ServerPurpose,
            ApplicationVersion = s.AppVersion ?? string.Empty,
            OperatingSystem = s.OperatingSystem ?? string.Empty,
            CpuSpec = s.CpuSpec ?? string.Empty,
            RamGb = s.RamGb,
            DiskStorageSummary = s.DiskStorageSummary ?? string.Empty,
            BackupMethod = s.BackupMethod ?? string.Empty,
            BackupFrequency = s.BackupFrequency ?? string.Empty,
            BackupRetentionPeriod = s.BackupRetentionPeriod ?? string.Empty,
            HardwareSpecStatus = s.HwSpecRag,
            HardwareSpecComment = s.HwSpecComment ?? string.Empty,
            ApplicationVersionStatus = s.AppVersionRag,
            ApplicationVersionComment = s.AppVersionComment ?? string.Empty,
            CpuUsagePercent = (int)Math.Round(s.LatestCpuUsagePct ?? 0),
            RamUsageGb = (double)(s.LatestRamUsageGb ?? 0),
            Drives = DeserializeList<ServerDrive>(s.DrivesJson),
            Services = DeserializeList<ServerService>(s.ServicesJson),
            Automations = DeserializeList<ServerAutomation>(s.AutomationsJson)
        }).ToList();
    }

    public async Task<ServerMutationResult> CreateServerAsync(MasterServer server, string actorEmail, CancellationToken ct = default)
    {
        var name = server.ServerName.Trim();
        if (await db.MasterServers.AnyAsync(s => s.ServerName == name, ct))
        {
            return new ServerMutationResult(ServerMutationStatus.NameTaken);
        }

        Guid? accountId = null;
        if (Guid.TryParse(server.AccountId, out var aid))
        {
            if (!await db.Accounts.AnyAsync(a => a.Id == aid && a.ArchivedAt == null, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
            }
            accountId = aid;
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var entity = new SamMasterServer
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ServerName = name,
            CreatedAt = now,
            CreatedByUserId = actor?.Id
        };
        ApplyServerFields(entity, server, actor?.Id, now);
        db.MasterServers.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "ServerCreated", "samsync", "master_servers", entity.Id, new { entity.ServerName, entity.AccountId }, now);
        await db.SaveChangesAsync(ct);

        return new ServerMutationResult(ServerMutationStatus.Success, (await GetServersAsync(ct)).First(s => s.Id == entity.Id.ToString()));
    }

    public async Task<ServerMutationResult> UpdateServerAsync(string id, MasterServer updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var serverId)) return new ServerMutationResult(ServerMutationStatus.NotFound);
        var entity = await db.MasterServers.FirstOrDefaultAsync(s => s.Id == serverId && s.ArchivedAt == null, ct);
        if (entity is null) return new ServerMutationResult(ServerMutationStatus.NotFound);

        var name = updated.ServerName.Trim();
        if (!string.IsNullOrWhiteSpace(name) && name != entity.ServerName)
        {
            if (await db.MasterServers.AnyAsync(s => s.ServerName == name && s.Id != serverId, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.NameTaken);
            }
            entity.ServerName = name;
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        ApplyServerFields(entity, updated, actor?.Id, now);
        AddAuditLog(actor?.Id, actorEmail, "ServerUpdated", "samsync", "master_servers", entity.Id,
            new { entity.ServerName, entity.AppVersion, entity.HwSpecRag, entity.AppVersionRag }, now);
        await db.SaveChangesAsync(ct);

        return new ServerMutationResult(ServerMutationStatus.Success, (await GetServersAsync(ct)).First(s => s.Id == id));
    }

    /// <summary>
    /// Copies the fields a person edits on the Servers tab. The account link and the
    /// telemetry (CPU/RAM usage, drives, services, automations) come from monitoring and are left alone.
    /// </summary>
    private static void ApplyServerFields(SamMasterServer entity, MasterServer src, Guid? actorId, DateTimeOffset now)
    {
        entity.ServerOwner = src.Owner;
        entity.ServerPurpose = src.Purpose;
        entity.AppVersion = NullIfBlank(src.ApplicationVersion);
        entity.OperatingSystem = NullIfBlank(src.OperatingSystem);
        entity.CpuSpec = NullIfBlank(src.CpuSpec);
        entity.RamGb = src.RamGb;
        entity.DiskStorageSummary = NullIfBlank(src.DiskStorageSummary);
        entity.BackupMethod = NullIfBlank(src.BackupMethod);
        entity.BackupFrequency = NullIfBlank(src.BackupFrequency);
        entity.BackupRetentionPeriod = NullIfBlank(src.BackupRetentionPeriod);
        entity.HwSpecRag = src.HardwareSpecStatus;
        entity.HwSpecComment = NullIfBlank(src.HardwareSpecComment);
        entity.AppVersionRag = src.ApplicationVersionStatus;
        entity.AppVersionComment = NullIfBlank(src.ApplicationVersionComment);
        entity.OverallRag = ServerValidation.WorstRag(src.HardwareSpecStatus, src.ApplicationVersionStatus);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;
    }

    private void AddAuditLog(
        Guid? actorUserId,
        string actorEmail,
        string action,
        string entitySchema,
        string entityTable,
        Guid? entityId,
        object diff,
        DateTimeOffset now,
        PlatformDbContext? to = null)
    {
        (to ?? db).AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = entitySchema,
            EntityTable = entityTable,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail, data = diff }, JsonOptions),
            OccurredAt = now
        });
    }

    private async Task<SharedUser?> FindUserByEmailAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        return await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
    }

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? []; }
        catch { return []; }
    }

    private static T? DeserializeObject<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, JsonOptions); }
        catch { return null; }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
