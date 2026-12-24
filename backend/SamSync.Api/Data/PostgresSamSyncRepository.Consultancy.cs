using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Consultancy projects and their tasks.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<ConsultancyProject>> GetProjectsAsync(CancellationToken ct = default)
    {
        var projects = await db.ConsultancyProjects.AsNoTracking()
            .Where(p => p.ArchivedAt == null)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
        var accountIds = projects.Select(p => p.AccountId).Distinct().ToList();
        var userIds = projects.SelectMany(p => new[] { p.ConsultantUserId, p.OwnerUserId }).OfType<Guid>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return projects.Select(p => new ConsultancyProject
        {
            Id = p.Id.ToString(),
            ProjectName = p.ProjectName,
            AccountId = p.AccountId.ToString(),
            AccountName = accounts.TryGetValue(p.AccountId, out var an) ? an : string.Empty,
            Consultant = p.ConsultantUserId is Guid cu && users.TryGetValue(cu, out var cn) ? cn : string.Empty,
            ConsultantUserId = p.ConsultantUserId?.ToString(),
            OwnerName = p.OwnerUserId is Guid ou && users.TryGetValue(ou, out var on) ? on : string.Empty,
            OwnerUserId = p.OwnerUserId?.ToString(),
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
        // Issue #410: the controller has checked the account; never attach the project to some other one.
        var accountId = Guid.Parse(project.AccountId);
        var now = DateTimeOffset.UtcNow;

        var entity = new SamConsultancyProject
        {
            Id = id,
            AccountId = accountId,
            // Whoever creates it, unless they picked someone
            ConsultantUserId = Assign(project.ConsultantUserId, null) ?? actor?.Id,
            OwnerUserId = Assign(project.OwnerUserId, null),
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
            // Issue #492: no signed-in user to tell, so the Admins and Leads, asked for by name
            recipientRoles = actor is null ? new[] { "Admin", "Lead" } : null,
            title = "Consultancy Project Created",
            message = $"Project '{project.ProjectName}' was created.",
            deepLinkUrl = $"/consultancy/{id}"
        }, ct: ct);
        await db.SaveChangesAsync(ct);

        project.Id = id.ToString();
        project.AccountId = accountId.ToString();
        project.ConsultantUserId = entity.ConsultantUserId?.ToString();
        if (entity.ConsultantUserId == actor?.Id && actor is not null) project.Consultant = actor.FullName;
        return project;
    }

    public async Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var projectId)) return null;
        var entity = await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId && p.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        entity.ConsultantUserId = Assign(updated.ConsultantUserId, entity.ConsultantUserId);
        entity.OwnerUserId = Assign(updated.OwnerUserId, entity.OwnerUserId);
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
        updated.ConsultantUserId = entity.ConsultantUserId?.ToString();
        updated.OwnerUserId = entity.OwnerUserId?.ToString();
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
        var projectIds = tasks.Select(t => t.ProjectId).OfType<Guid>().Distinct().ToList();
        var userIds = tasks.Select(t => t.AssignedUserId).OfType<Guid>().Distinct().ToList();
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return tasks.Select(t => new ConsultancyTask
        {
            Id = t.Id.ToString(),
            ProjectId = t.ProjectId?.ToString() ?? string.Empty,
            ProjectName = t.ProjectId is Guid pid && projects.TryGetValue(pid, out var pn) ? pn : string.Empty,
            TaskName = t.TaskName,
            Status = t.StatusCode,
            EstimatedHours = t.EstimatedHours,
            BookedDate = t.BookedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
            AssignedTo = t.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : string.Empty,
            AssignedUserId = t.AssignedUserId?.ToString()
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

        var assignedUserId = Assign(task.AssignedUserId, null);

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
        task.AssignedUserId = assignedUserId?.ToString();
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
        entity.AssignedUserId = Assign(updated.AssignedUserId, entity.AssignedUserId);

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
}
