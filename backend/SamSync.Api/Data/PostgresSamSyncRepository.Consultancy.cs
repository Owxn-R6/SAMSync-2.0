using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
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
        var userIds = projects.SelectMany(p => new[] { p.ConsultantUserId, p.CjtUserId }).OfType<Guid>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        var projectIds = projects.Select(p => p.Id).ToList();
        var lines = await SowLinesAsync(projectIds, ct);
        var tasks = await TaskHoursAsync(projectIds, ct);

        return projects.Select(p => Timed(p, tasks[p.Id].ToList(), users, new ConsultancyProject
        {
            Id = p.Id.ToString(),
            ProjectName = p.ProjectName,
            AccountId = p.AccountId.ToString(),
            AccountName = accounts.TryGetValue(p.AccountId, out var an) ? an : string.Empty,
            Consultant = p.ConsultantUserId is Guid cu && users.TryGetValue(cu, out var cn) ? cn.FullName : string.Empty,
            ConsultantUserId = p.ConsultantUserId?.ToString() ?? string.Empty,
            Cjt = p.CjtUserId is Guid cj && users.TryGetValue(cj, out var cjtName) ? cjtName.FullName : string.Empty,
            CjtUserId = p.CjtUserId?.ToString() ?? string.Empty,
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
            DueDate = p.DueOn?.ToString("yyyy-MM-dd") ?? string.Empty,
            WaitingOn = p.WaitingOn,
            CompletedAt = p.CompletedAt is { } done ? NoteTime(done) : string.Empty,
            Description = p.Description ?? string.Empty,
            SowRequired = p.SowRequired,
            SowState = SowRules.State(lines[p.Id].ToList()),
            TaskTemplateId = p.TaskTemplateId
        })).ToList();
    }

    private async Task<ILookup<Guid, TaskHours>> TaskHoursAsync(List<Guid> projectIds, CancellationToken ct)
        => (await db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null && t.ProjectId != null && projectIds.Contains(t.ProjectId.Value))
                .Select(t => new { t.ProjectId, t.EstimatedHours, t.ActualHours, t.StatusCode }).ToListAsync(ct))
            .ToLookup(t => t.ProjectId!.Value, t => new TaskHours(t.EstimatedHours, t.ActualHours, t.StatusCode == SowRules.Completed));

    /// <summary>The time summary and who needs replacing, onto what is sent.</summary>
    private static ConsultancyProject Timed(SamConsultancyProject p, IReadOnlyCollection<TaskHours> tasks, IReadOnlyDictionary<Guid, SharedUser> users, ConsultancyProject shown)
    {
        SharedUser? Person(Guid? id) => id is Guid g ? users.GetValueOrDefault(g) : null;
        shown.Time = ProjectTime.Summary(p.SowRequired, p.EstimatedHours, tasks);
        shown.ConsultantReplaceReason = ProjectTime.ReplaceReason(p, Person(p.ConsultantUserId), TeamWork.Projects);
        shown.CjtReplaceReason = ProjectTime.ReplaceReason(p, Person(p.CjtUserId), TeamWork.ProjectCjt);
        shown.ConsultantNeedsReplacing = shown.ConsultantReplaceReason.Length > 0;
        shown.CjtNeedsReplacing = shown.CjtReplaceReason.Length > 0;
        return shown;
    }

    private async Task<ConsultancyProject> TimedAsync(SamConsultancyProject p, ConsultancyProject shown, CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking().Where(u => u.Id == p.ConsultantUserId || u.Id == p.CjtUserId).ToDictionaryAsync(u => u.Id, ct);
        return Timed(p, (await TaskHoursAsync([p.Id], ct))[p.Id].ToList(), users, shown);
    }

    private async Task<ILookup<Guid, SamSowLine>> SowLinesAsync(List<Guid> projectIds, CancellationToken ct)
        => (await db.SowLines.AsNoTracking().Where(l => projectIds.Contains(l.ProjectId)).ToListAsync(ct)).ToLookup(l => l.ProjectId);

    public async Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(project.Status) && project.Status != SowRules.NewStatus)
            throw new SowRefusedException("A new project starts as New, until its statement of work is created.");
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(project.Id, out var parsed) ? parsed : Guid.NewGuid();
        // Issue #410: the controller has checked the account; never attach the project to some other one.
        var accountId = Guid.Parse(project.AccountId);
        var now = DateTimeOffset.UtcNow;

        var entity = new SamConsultancyProject
        {
            Id = id,
            AccountId = accountId,
            // Whoever creates it, unless they pick someone
            ConsultantUserId = UserIdOf(project.ConsultantUserId) ?? (TeamWork.Allows(actor?.TeamName, TeamWork.Projects) ? actor?.Id : null),
            CjtUserId = UserIdOf(project.CjtUserId),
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
            BookedAt = LondonClock.ParseBooked(project.BookedDate),
            DueOn = DateOnly.TryParseExact(project.DueDate, "yyyy-MM-dd", out var due) ? due : null,
            WaitingOn = (project.WaitingOn ?? string.Empty).Trim(),
            Description = project.Description,
            SowRequired = true,
            TaskTemplateId = (project.TaskTemplateId ?? string.Empty).Trim(),
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.ConsultancyProjects.Add(entity);
        db.ConsultancyTasks.Add(await SowRules.NewTaskAsync(db, entity, SowRules.CreateSowTask, 1, actor?.Id, now, ct));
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
        (project.Status, project.SowRequired, project.SowState, project.TaskTemplateId) = (entity.StatusCode, true, "None", entity.TaskTemplateId);
        project.WaitingOn = entity.WaitingOn;
        project.AccountId = accountId.ToString();
        project.ConsultantUserId = entity.ConsultantUserId?.ToString() ?? string.Empty;
        project.Consultant = await UserNameAsync(entity.ConsultantUserId, ct);
        project.CjtUserId = entity.CjtUserId?.ToString() ?? string.Empty;
        project.Cjt = await UserNameAsync(entity.CjtUserId, ct);
        return await TimedAsync(entity, project, ct);
    }

    public async Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var projectId)) return null;
        ConsultancyProject? result = null;
        await InTransactionAsync(async () => (result = await SaveProjectAsync(projectId, updated, actorEmail, ct)) is not null, ct);
        return result;
    }

    private async Task<ConsultancyProject?> SaveProjectAsync(Guid projectId, ConsultancyProject updated, string actorEmail, CancellationToken ct)
    {
        var entity = await SowRules.LockAsync(db, projectId, ct);
        if (entity is not { ArchivedAt: null }) return null;
        var lines = await SowRules.LinesAsync(db, projectId, ct);
        if (SowRules.ProjectStatusProblem(entity, lines, entity.StatusCode, updated.Status) is { } refused) throw new SowRefusedException(refused);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        entity.ProjectName = updated.ProjectName;
        // Issue #486: a changed consultant used to be dropped without a word
        entity.ConsultantUserId = UserIdOf(updated.ConsultantUserId);
        entity.CjtUserId = UserIdOf(updated.CjtUserId);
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
        entity.BookedAt = LondonClock.ParseBooked(updated.BookedDate) ?? entity.BookedAt;
        entity.DueOn = DateOnly.TryParseExact(updated.DueDate, "yyyy-MM-dd", out var due) ? due : null;
        entity.WaitingOn = (updated.WaitingOn ?? string.Empty).Trim();
        entity.Description = updated.Description;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.UpdatedByUserId = actor?.Id;

        await db.SaveChangesAsync(ct);
        updated.Id = projectId.ToString();
        (updated.SowRequired, updated.SowState, updated.TaskTemplateId) = (entity.SowRequired, SowRules.State(lines), entity.TaskTemplateId);
        updated.WaitingOn = entity.WaitingOn;
        updated.Consultant = await UserNameAsync(entity.ConsultantUserId, ct);
        updated.Cjt = await UserNameAsync(entity.CjtUserId, ct);
        return await TimedAsync(entity, updated, ct);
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
        var tasks = await db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.CreatedAt).ThenBy(t => t.TaskName).ToListAsync(ct);
        return await ShownAsync(tasks, ct);
    }

    private async Task<List<ConsultancyTask>> ShownAsync(List<SamConsultancyTask> tasks, CancellationToken ct)
    {
        var projectIds = tasks.Select(t => t.ProjectId).OfType<Guid>().Distinct().ToList();
        var userIds = tasks.Select(t => t.AssignedUserId).OfType<Guid>().Distinct().ToList();
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var lines = await SowLinesAsync(projects.Values.Where(p => p.SowRequired).Select(p => p.Id).ToList(), ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return tasks.Select(t =>
        {
            var project = t.ProjectId is Guid pid ? projects.GetValueOrDefault(pid) : null;
            return new ConsultancyTask
            {
                Id = t.Id.ToString(),
                ProjectId = t.ProjectId?.ToString() ?? string.Empty,
                ProjectName = project?.ProjectName ?? string.Empty,
                TaskName = t.TaskName,
                Status = t.StatusCode,
                EstimatedHours = t.EstimatedHours,
                ActualHours = t.ActualHours,
                PlanFixed = ProjectTime.PlanFixed(project, t.SowKey),
                BookedDate = t.BookedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
                AssignedTo = t.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : string.Empty,
                AssignedUserId = t.AssignedUserId?.ToString() ?? string.Empty,
                SortOrder = t.SortOrder,
                SowKey = t.SowKey,
                SowVersion = t.SowVersion,
                OutOfDate = t.SowOutOfDate,
                BlockedReason = SowRules.Blocked(project, project is null ? [] : lines[project.Id].ToList(), t.SowKey, t.SowVersion, t.SowOutOfDate)
            };
        }).ToList();
    }

    public async Task<ConsultancyTask> CreateTaskAsync(ConsultancyTask task, string actorEmail, CancellationToken ct = default)
    {
        var id = Guid.TryParse(task.Id, out var parsed) ? parsed : Guid.NewGuid();
        ConsultancyTask created = task;
        await InTransactionAsync(async () =>
        {
            created = await AddTaskAsync(id, task, actorEmail, ct);
            return true;
        }, ct);
        return created;
    }

    private async Task<ConsultancyTask> AddTaskAsync(Guid id, ConsultancyTask task, string actorEmail, CancellationToken ct)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        Guid? projectId = Guid.TryParse(task.ProjectId, out var pid) ? pid : null;
        if (!projectId.HasValue && !string.IsNullOrWhiteSpace(task.ProjectName))
        {
            var matchedProj = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ArchivedAt == null && p.ProjectName == task.ProjectName, ct);
            projectId = matchedProj?.Id;
        }

        var entity = new SamConsultancyTask
        {
            Id = id,
            ProjectId = projectId,
            AssignedUserId = UserIdOf(task.AssignedUserId),
            TaskName = task.TaskName,
            StatusCode = string.IsNullOrWhiteSpace(task.Status) ? "New" : task.Status,
            EstimatedHours = task.EstimatedHours,
            ActualHours = ProjectTime.Tidy(task.ActualHours),
            BookedAt = LondonClock.ParseBooked(task.BookedDate),
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        var project = projectId is Guid of ? await SowRules.LockAsync(db, of, ct) : null;
        await SowRules.CheckTaskAsync(db, project, entity, before: null, ct);
        ProjectTime.CheckCompleting(projectId is not null, SowRules.NewStatus, entity.StatusCode, entity.ActualHours);
        db.ConsultancyTasks.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "TaskCreated", "samsync", "consultancy_tasks", id, new { task.TaskName, task.Status, entity.ActualHours }, now);
        await db.SaveChangesAsync(ct);
        return (await ShownAsync([entity], ct))[0];
    }

    public async Task<ConsultancyTask?> UpdateTaskAsync(string id, ConsultancyTask updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var taskId)) return null;
        ConsultancyTask? result = null;
        await InTransactionAsync(async () => (result = await SaveTaskAsync(taskId, updated, actorEmail, ct)) is not null, ct);
        return result;
    }

    /// <summary>The task with its project locked, or null when it isn't there.</summary>
    private async Task<(SamConsultancyTask Task, SamConsultancyProject? Project)?> LockTaskAsync(Guid taskId, CancellationToken ct)
    {
        var at = await db.ConsultancyTasks.AsNoTracking().Where(t => t.Id == taskId && t.ArchivedAt == null).Select(t => new { t.ProjectId }).FirstOrDefaultAsync(ct);
        if (at is null) return null;
        var project = at.ProjectId is Guid pid ? await SowRules.LockAsync(db, pid, ct) : null;
        // Read after the lock, so it's what the last writer left
        var entity = await db.ConsultancyTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.ArchivedAt == null, ct);
        return entity is null ? null : (entity, project);
    }

    private async Task<ConsultancyTask?> SaveTaskAsync(Guid taskId, ConsultancyTask updated, string actorEmail, CancellationToken ct)
    {
        if (await LockTaskAsync(taskId, ct) is not var (entity, project)) return null;
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var before = new SowTaskBefore(entity.StatusCode, entity.BookedAt, entity.AssignedUserId);
        var (planned, taken) = (entity.EstimatedHours, entity.ActualHours);
        // Read before the check below, which can lock the SOW in this same write
        var planFixed = ProjectTime.PlanFixed(project, entity.SowKey);
        if (planFixed && updated.EstimatedHours != planned) throw new SowRefusedException(ProjectTime.PlanIsFixed);

        if (Guid.TryParse(updated.ProjectId, out var pid) && pid != entity.ProjectId)
        {
            var to = await SowRules.LockAsync(db, pid, ct);
            if (project is { SowRequired: true } || to is { SowRequired: true }) throw new SowRefusedException(SowRules.CantMove);
            (entity.ProjectId, project) = (pid, to);
        }
        entity.AssignedUserId = UserIdOf(updated.AssignedUserId);

        entity.TaskName = updated.TaskName;
        entity.StatusCode = string.IsNullOrWhiteSpace(updated.Status) ? entity.StatusCode : updated.Status;
        entity.EstimatedHours = updated.EstimatedHours;
        entity.ActualHours = ProjectTime.Tidy(updated.ActualHours);
        if (string.IsNullOrEmpty(updated.BookedDate)) entity.BookedAt = null;
        else if (LondonClock.ParseBooked(updated.BookedDate) is { } bd) entity.BookedAt = bd;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        await SowRules.CheckTaskAsync(db, project, entity, before, ct);
        ProjectTime.CheckCompleting(entity.ProjectId is not null, before.Status, entity.StatusCode, entity.ActualHours);
        AddAuditLog(actor?.Id, actorEmail, "TaskUpdated", "samsync", "consultancy_tasks", entity.Id, new
        {
            entity.TaskName, entity.StatusCode,
            actualHours = entity.ActualHours == taken ? null : new { from = taken, to = entity.ActualHours },
            estimatedHours = entity.EstimatedHours == planned ? null : new { from = planned, to = entity.EstimatedHours },
        }, now);
        await db.SaveChangesAsync(ct);
        return (await ShownAsync([entity], ct))[0];
    }

    public async Task<ConsultancyTask?> ConfirmTaskAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var taskId)) return null;
        ConsultancyTask? result = null;
        await InTransactionAsync(async () =>
        {
            if (await LockTaskAsync(taskId, ct) is not var (entity, _)) return false;
            if (entity.SowOutOfDate)
            {
                var actor = await FindUserByEmailAsync(actorEmail, ct);
                var now = DateTimeOffset.UtcNow;
                (entity.SowOutOfDate, entity.UpdatedAt, entity.UpdatedByUserId) = (false, now, actor?.Id);
                AddAuditLog(actor?.Id, actorEmail, "TaskConfirmed", "samsync", "consultancy_tasks", entity.Id, new { entity.TaskName }, now);
                await db.SaveChangesAsync(ct);
            }
            result = (await ShownAsync([entity], ct))[0];
            return true;
        }, ct);
        return result;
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
