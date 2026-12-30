using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>A rule of the SOW says no. The message is shown to the person as it is (409).</summary>
public sealed class SowRefusedException(string message) : Exception(message);

public sealed record SowTask(string Key, string Name, decimal Hours, int SortOrder);

/// <summary>What a task was before a write. Null for one that is being added to the project.</summary>
public sealed record SowTaskBefore(string Status, DateTimeOffset? BookedAt, Guid? AssignedUserId);

/// <summary>
/// Issues #770-#773: a project's statement of work drives its tasks. The one copy of the rules, for everything that writes a
/// project or a task. Only projects with SowRequired are held to them, except that every project's tasks go to SAM Technical
/// (#772). Callers that write lock the project row first.
/// </summary>
public static class SowRules
{
    public const string SowTaskKey = "sow";
    public const string Completed = "Completed", NewStatus = "New";
    public const string CreateFirst = "Create the statement of work before adding tasks.";
    public const string CreateBeforeMoving = "Create the statement of work before moving this project on.";
    public const string SignFirst = "Mark the SOW as signed before booking or completing this task.";
    public const string SignBeforeCompleting = "Mark the SOW as signed before completing this project.";
    public const string ConfirmFirst = "Confirm this task against the new SOW, or delete it.";
    public const string WrongTeam = "Give this task to somebody in the SAM Technical team.";
    public const string CantMove = "A task can't be moved to or from this project. Delete it and add it where it belongs.";

    // Gaps between the groups, so a new item sorts into its own
    private const int SowSort = 10_000, StepSort = 20_000, PlatformSort = 30_000, SsoSort = 40_000, ExtenderSort = 50_000,
        ConnectorSort = 60_000, OtherSort = 70_000, HandSort = 80_000, TestSort = 90_000, BuildSort = 100_000;
    private const int MostSingleExtenders = 20;
    private const decimal MostHours = 99_999;   // numeric(7,2)

    /// <summary>The planned hours of an item's "Set up" task when its SOW line says none. These item types can carry hours.</summary>
    public static readonly IReadOnlyDictionary<string, decimal> DefaultHours = new Dictionary<string, decimal>
    {
        ["Platform"] = 4, ["SSO"] = 1, ["Connector"] = 1, ["Extenders"] = 1, ["Other"] = 1,
    };

    // ------------------------------------------------------------ the SOW's lines

    /// <summary>Lines that still count: not a "Taken back" line, and not one that was taken back.</summary>
    public static List<SamSowLine> Live(IReadOnlyCollection<SamSowLine> lines)
    {
        var gone = lines.Select(l => l.TakesBackId).OfType<Guid>().ToHashSet();
        return lines.Where(l => l.Kind != SamSowLine.TakenBack && !gone.Contains(l.Id)).ToList();
    }

    public static int Version(IReadOnlyCollection<SamSowLine> lines) => lines.Count == 0 ? 1 : lines.Max(l => l.Version);

    /// <summary>The current version's live lines. Everything about scope uses only these.</summary>
    public static List<SamSowLine> Current(IReadOnlyCollection<SamSowLine> lines)
    {
        var version = Version(lines);
        return Live(lines).Where(l => l.Version == version).ToList();
    }

    public static bool Created(IReadOnlyCollection<SamSowLine> lines) => Current(lines).Any(l => l.Kind is SamSowLine.Agreed or SamSowLine.Added);
    public static bool Signed(IReadOnlyCollection<SamSowLine> lines) => Current(lines).Any(l => l.Kind == SamSowLine.Signed);
    public static string State(IReadOnlyCollection<SamSowLine> lines) => Signed(lines) ? "Signed" : Created(lines) ? "Created" : "None";

    private static bool SameItem(SamSowLine a, SamSowLine b) => a.ItemType == b.ItemType && string.Equals(a.Item, b.Item, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<SamSowLine> InOrder(IEnumerable<SamSowLine> lines)
        => lines.OrderBy(l => l.RecordedAt).ThenBy(l => Array.IndexOf(SamSowLine.ItemTypes, l.ItemType)).ThenBy(l => l.Item, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => Array.IndexOf(SamSowLine.Kinds, l.Kind));

    /// <summary>The named things of one type still in scope: agreed or added, and not left out.</summary>
    private static List<string> Named(List<SamSowLine> current, string type)
        => InOrder(current.Where(l => l.ItemType == type && l.Kind is SamSowLine.Agreed or SamSowLine.Added
                && !current.Any(x => x.Kind == SamSowLine.LeftOut && SameItem(x, l))))
            .Select(l => l.Item).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static decimal HoursOf(List<SamSowLine> current, string type, string name)
        => InOrder(current.Where(l => l.ItemType == type && l.Kind is SamSowLine.Agreed or SamSowLine.Added && string.Equals(l.Item, name, StringComparison.OrdinalIgnoreCase)))
            .Select(l => l.Hours).LastOrDefault(h => h is not null) ?? DefaultHours[type];

    /// <summary>The hours of each Extender still in scope, in the order they were agreed.</summary>
    private static IEnumerable<decimal?> EachExtender(List<SamSowLine> current)
        => InOrder(current.Where(l => l.ItemType == "Extenders" && l.Kind is SamSowLine.Agreed or SamSowLine.Added))
            .SelectMany(l => Enumerable.Repeat(l.Hours, l.Quantity ?? 0)).Take(Quantity(current, "Extenders"));

    /// <summary>Devices or Extenders still in scope. A "Left out" with no number leaves them all out.</summary>
    private static int Quantity(List<SamSowLine> current, string type)
    {
        var agreed = current.Where(l => l.ItemType == type && l.Kind is SamSowLine.Agreed or SamSowLine.Added).Sum(l => (long)(l.Quantity ?? 0));
        var left = current.Where(l => l.ItemType == type && l.Kind == SamSowLine.LeftOut).Sum(l => (long?)l.Quantity ?? agreed);
        return (int)Math.Clamp(agreed - left, 0, int.MaxValue);
    }

    // ------------------------------------------------------------ the tasks

    /// <summary>The standard steps of a work type, also used by the task spawner.</summary>
    public static IReadOnlyList<(string TaskName, int EstimatedHours)> StandardSteps(string? workType)
    {
        return (workType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "healthcheck" => new[]
            {
                ("Pre-Engagement Discovery & Access Check", 2),
                ("Platform Telemetry & License Audit", 6),
                ("Draft Healthcheck Recommendations", 4),
                ("Customer Executive Sign-Off Presentation", 2)
            },
            "implementation" => new[]
            {
                ("Kick-Off & Architecture Design Workshop", 4),
                ("Core Server / Connector Deployment", 8),
                ("Discovery & Inventory Source Integration", 6),
                ("UAT Validation & Knowledge Transfer", 4),
                ("Production Handover & Closure", 2)
            },
            "migration" => new[]
            {
                ("Legacy Platform Inventory & Baseline", 4),
                ("Target Environment Provisioning", 6),
                ("Data & Connector Migration Cutover", 8),
                ("Agent / Inventory Re-Pointing", 6),
                ("Parity Reconciliation & Verification", 4),
                ("Legacy Environment Decommission", 2)
            },
            "upgrade" => new[]
            {
                ("Pre-Upgrade Snapshot & Compatibility Check", 2),
                ("Staging Upgrade & Smoke Tests", 4),
                ("Production Maintenance Window Upgrade", 4),
                ("Connector & Data Feed Verification", 2),
                ("Post-Upgrade Sign-Off", 2)
            },
            _ => new[]
            {
                ("Scoping & Requirements Review", 2),
                ("Statement of Work & Effort Estimate", 2)
            }
        };
    }

    public static SowTask CreateSowTask => new(SowTaskKey, "Create the statement of work", 2, SowSort);

    /// <summary>The tasks a project should have, in order. Just the SOW task until there is a SOW or an override.</summary>
    public static List<SowTask> Tasks(string workType, ProjectTemplate? template, IReadOnlyCollection<SamSowLine> lines, bool overridden)
    {
        var tasks = new List<SowTask> { CreateSowTask };
        if (!overridden && !Created(lines)) return tasks;
        var keys = new HashSet<string> { SowTaskKey };
        void Add(string key, string name, decimal hours, int group)
        {
            if (keys.Add(key = key.ToLowerInvariant())) tasks.Add(new SowTask(key, name, Math.Min(hours, MostHours), group + tasks.Count(t => t.SortOrder >= group && t.SortOrder < group + 10_000) * 10));
        }

        // A created SOW's items are Implementation's steps; overridden without one, it has the standard list. The SOW task covers the estimate
        var steps = template is not null ? template.Tasks.Select(t => (TaskName: t.Name.Trim(), t.EstimatedHours))
            : Created(lines) && string.Equals(workType?.Trim(), "Implementation", StringComparison.OrdinalIgnoreCase) ? []
            : StandardSteps(workType).Where(s => s.TaskName != "Statement of Work & Effort Estimate");
        foreach (var (name, hours) in steps)
        {
            // A template can name two tasks alike: both are made
            var key = $"step:{name}";
            for (var n = 2; keys.Contains(key.ToLowerInvariant()); n++) key = $"step:{name}#{n}";
            Add(key, name, hours, StepSort);
        }

        var current = Current(lines);
        var (platforms, ssos, connectors, extenders) = (Named(current, "Platform"), Named(current, "SSO"), Named(current, "Connector"), Quantity(current, "Extenders"));
        foreach (var p in platforms) Add($"platform:{p}", $"Set up {p}", HoursOf(current, "Platform", p), PlatformSort);
        foreach (var s in ssos) Add($"sso:{s}", $"Set up single sign-on and user access ({s})", HoursOf(current, "SSO", s), SsoSort);
        var each = EachExtender(current).Select(h => h ?? DefaultHours["Extenders"]);
        if (extenders > MostSingleExtenders) Add($"extenders:{extenders}", $"Set up {extenders} Extenders", each.Sum(), ExtenderSort);
        else foreach (var (hours, i) in each.Select((h, i) => (h, i))) Add($"extender:{i + 1}", $"Set up Extender {i + 1}", hours, ExtenderSort);
        foreach (var c in connectors) Add($"connector:{c}", $"Set up {c} connector", HoursOf(current, "Connector", c), ConnectorSort);
        foreach (var o in Named(current, "Other")) Add($"other:{o}", o, HoursOf(current, "Other", o), OtherSort);

        foreach (var p in platforms) Add($"test:platform:{p}", $"Test {p}", 0.5m, TestSort);
        if (ssos.Count > 0) Add("test:sso", "Test user access after single sign-on", 0.5m, TestSort);
        if (extenders > MostSingleExtenders) Add($"test:extenders:{extenders}", $"Test {extenders} Extenders", extenders * 0.5m, TestSort);
        else for (var n = 1; n <= extenders; n++) Add($"test:extender:{n}", $"Test Extender {n}", 0.5m, TestSort);
        foreach (var c in connectors) Add($"test:connector:{c}", $"Test {c} connector", 0.5m, TestSort);

        Add("build", "Create the build sheet", 2, BuildSort);
        return tasks;
    }

    /// <summary>The lines that start the next version: the live scope, agreed again and not yet signed.</summary>
    public static List<SamSowLine> NextVersion(IReadOnlyCollection<SamSowLine> lines, Guid actorId, DateTimeOffset now)
    {
        var current = Current(lines);
        var next = new List<SamSowLine>();
        void Copy(SamSowLine of, string kind, int? quantity, decimal? hours) => next.Add(new SamSowLine
        {
            Id = Guid.NewGuid(), ProjectId = of.ProjectId, Version = of.Version + 1, Kind = kind, ItemType = of.ItemType, Item = of.Item, Quantity = quantity, Hours = hours,
            Reason = of.Reason, HappenedOn = of.HappenedOn, AgreedByContactId = of.AgreedByContactId, RecordedAt = now, RecordedByUserId = actorId,
        });
        foreach (var type in SamSowLine.ItemTypes)
        {
            var agreed = InOrder(current.Where(l => l.ItemType == type && l.Kind is SamSowLine.Agreed or SamSowLine.Added)).ToList();
            // One line for each different number of hours an Extender has
            if (type == "Extenders")
                foreach (var same in EachExtender(current).GroupBy(h => h)) Copy(agreed[0], SamSowLine.Agreed, Math.Min(same.Count(), 10_000_000), same.Key);
            else if (type == "Devices")
            {
                if (agreed.Count > 0 && Quantity(current, type) is var quantity and > 0) Copy(agreed[0], SamSowLine.Agreed, Math.Min(quantity, 10_000_000), null);
            }
            else foreach (var name in Named(current, type))
            {
                var of = agreed.First(l => string.Equals(l.Item, name, StringComparison.OrdinalIgnoreCase));
                Copy(of, SamSowLine.Agreed, of.Quantity, HoursOf(current, type, name) is var h && agreed.Any(l => l.Hours is not null && string.Equals(l.Item, name, StringComparison.OrdinalIgnoreCase)) ? h : null);
            }
        }
        foreach (var l in current.Where(l => l.Kind == SamSowLine.NotIncluded)) Copy(l, l.Kind, l.Quantity, null);
        return next;
    }

    // ------------------------------------------------------------ what's refused

    /// <summary>Why this task can't be booked or completed now. Null when it can.</summary>
    public static string? Blocked(SamConsultancyProject? project, IReadOnlyCollection<SamSowLine> lines, string sowKey, int? sowVersion, bool outOfDate)
    {
        if (project is not { SowRequired: true } || sowKey == SowTaskKey) return null;
        if (outOfDate) return ConfirmFirst;
        if (project.SowOverrideAt is not null || Signed(lines)) return null;
        // A task of an older version that isn't flagged was confirmed, or done: it carries on
        return (sowVersion ?? Version(lines)) < Version(lines) ? null : SignFirst;
    }

    public static string? ProjectStatusProblem(SamConsultancyProject project, IReadOnlyCollection<SamSowLine> lines, string from, string to)
    {
        if (!project.SowRequired || project.SowOverrideAt is not null || from == to) return null;
        if (to != NewStatus && !Created(lines)) return CreateBeforeMoving;
        return to == Completed && !Signed(lines) ? SignBeforeCompleting : null;
    }

    /// <summary>
    /// Every write of one task on a project goes through here, after the caller has locked the project and set the task's new
    /// values. Refuses what the rules refuse, puts an added task in its place, and locks the SOW when work starts.
    /// </summary>
    public static async Task CheckTaskAsync(SamSyncDbContext db, SamConsultancyProject? project, SamConsultancyTask task, SowTaskBefore? before, CancellationToken ct)
    {
        if (project is null) return;
        // Every project, needing a SOW or not. Somebody already saved on it stays until changed
        if (task.AssignedUserId is Guid who && who != before?.AssignedUserId && !await TakesProjectTasksAsync(db, who, ct)) throw new SowRefusedException(WrongTeam);
        if (!project.SowRequired) return;
        var lines = await LinesAsync(db, project.Id, ct);
        if (before is null)
        {
            if (task.SowKey != SowTaskKey && project.SowOverrideAt is null && !Created(lines)) throw new SowRefusedException(CreateFirst);
            task.SowVersion ??= Version(lines);
            if (task.SortOrder == 0) task.SortOrder = HandSort;
        }

        var books = task.BookedAt is not null && task.BookedAt != before?.BookedAt;
        var moves = task.StatusCode != (before?.Status ?? NewStatus);
        if ((books || (moves && task.StatusCode == Completed))
            && Blocked(project, lines, task.SowKey, task.SowVersion, task.SowOutOfDate) is { } why) throw new SowRefusedException(why);

        // Nothing is locked while the SOW has nothing in it, or it could never be written
        if (project.SowLockedAt is null && task.SowKey != SowTaskKey && (books || (moves && task.StatusCode != NewStatus))
            && Current(lines).Count > 0 && (task.SowVersion == Version(lines) || Signed(lines)))
            project.SowLockedAt = DateTimeOffset.UtcNow;
    }

    public static async Task<bool> TakesProjectTasksAsync(SamSyncDbContext db, Guid userId, CancellationToken ct)
        => TeamWork.Allows(await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.TeamName).FirstOrDefaultAsync(ct), TeamWork.ProjectTasks);

    // ------------------------------------------------------------ the database

    public static Task<List<SamSowLine>> LinesAsync(SamSyncDbContext db, Guid projectId, CancellationToken ct)
        => db.SowLines.AsNoTracking().Where(l => l.ProjectId == projectId).ToListAsync(ct);

    /// <summary>Runs the work in one transaction, or in the caller's if there is one. A refusal rolls it back.</summary>
    public static Task<T> InTransactionAsync<T>(SamSyncDbContext db, Func<Task<T>> work, CancellationToken ct)
    {
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null) return work();
        var again = false;
        return db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // A retry starts clean, or what the failed try added would be saved twice
            if (again) db.ChangeTracker.Clear();
            again = true;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work();
            await tx.CommitAsync(ct);
            return result;
        });
    }

    /// <summary>Holds the project row until the transaction ends, so two people can't both pass a rule.</summary>
    public static async Task<SamConsultancyProject?> LockAsync(SamSyncDbContext db, Guid projectId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql()) await db.Database.ExecuteSqlAsync($"SELECT 1 FROM samsync.consultancy_projects WHERE id = {projectId} FOR UPDATE", ct);
        return await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
    }

    /// <summary>The "sow" task of a new project.</summary>
    public static async Task<SamConsultancyTask> NewTaskAsync(SamSyncDbContext db, SamConsultancyProject project, SowTask wanted, int version,
        Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        // The project's consultant, if they can take project tasks, else nobody
        var consultant = project.ConsultantUserId is Guid c
            ? await db.Users.AsNoTracking().Where(u => u.Id == c && u.IsActive && u.ArchivedAt == null && u.CanBeAssigned).Select(u => new { u.TeamName }).FirstOrDefaultAsync(ct)
            : null;
        return new SamConsultancyTask
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, TaskName = wanted.Name, EstimatedHours = wanted.Hours, SortOrder = wanted.SortOrder,
            SowKey = wanted.Key, SowVersion = version,
            AssignedUserId = consultant is not null && TeamWork.Allows(consultant.TeamName, TeamWork.ProjectTasks) ? project.ConsultantUserId : null,
            CreatedAt = now, CreatedByUserId = actorId, UpdatedAt = now, UpdatedByUserId = actorId,
        };
    }

    /// <summary>
    /// Until the SOW is locked, its tasks follow it: missing ones are added, and this version's ones whose item is gone are
    /// archived unless somebody has started or booked them. A task that stays keeps its name, hours and person, except that an item
    /// agreed again with other hours re-plans its "Set up" task while that is New with no time taken. Leaves the changes for the caller to save.
    /// </summary>
    /// <param name="before">The lines before this write.</param>
    public static async Task SyncTasksAsync(SamSyncDbContext db, SamConsultancyProject project, IReadOnlyCollection<SamSowLine> lines,
        IReadOnlyList<ProjectTemplate> templates, Guid? actorId, DateTimeOffset now, IReadOnlyCollection<SamSowLine> before, CancellationToken ct)
    {
        if (!project.SowRequired || project.SowLockedAt is not null) return;
        var template = templates.FirstOrDefault(t => string.Equals(t.Id.ToString(), project.TaskTemplateId, StringComparison.OrdinalIgnoreCase));
        var wanted = Tasks(project.WorkTypeCode, template, lines, project.SowOverrideAt is not null);
        var was = Tasks(project.WorkTypeCode, template, before, project.SowOverrideAt is not null).Select(t => (t.Key, t.Hours)).ToHashSet();
        var version = Version(lines);
        var have = (await db.ConsultancyTasks.Where(t => t.ProjectId == project.Id && t.ArchivedAt == null && t.SowKey != "").ToListAsync(ct))
            .ToDictionary(t => t.SowKey);
        foreach (var gone in have.Values.Where(t => t.SowVersion == version && t.SowKey != SowTaskKey
                     && t.StatusCode == NewStatus && t.BookedAt is null && t.ActualHours is null && wanted.All(w => w.Key != t.SowKey)))
            (gone.ArchivedAt, gone.UpdatedAt, gone.UpdatedByUserId) = (now, now, actorId);
        foreach (var w in wanted)
        {
            if (!have.TryGetValue(w.Key, out var task)) db.ConsultancyTasks.Add(await NewTaskAsync(db, project, w, version, actorId, now, ct));
            else
            {
                if (task.SortOrder != w.SortOrder) (task.SortOrder, task.UpdatedAt) = (w.SortOrder, now);
                if (w.SortOrder is >= PlatformSort and < HandSort && !was.Contains((w.Key, w.Hours)) && task.EstimatedHours != w.Hours
                    && task.StatusCode == NewStatus && task.ActualHours is null)
                    (task.EstimatedHours, task.UpdatedAt, task.UpdatedByUserId) = (w.Hours, now, actorId);
            }
        }
    }
}
