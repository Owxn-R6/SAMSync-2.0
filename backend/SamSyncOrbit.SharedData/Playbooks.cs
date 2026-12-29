using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>One task of a <see cref="Playbook"/>: due DueDays calendar days after the playbook starts, for the account's
/// person in AssignTo (one of <see cref="Playbook.Roles"/>), else the account's SAM Support owner.</summary>
public sealed record PlaybookTask(string Name, int DueDays, string AssignTo);

/// <summary>
/// Issue #551: a named set of tasks (At-risk, Onboarding, Pre-renewal) started on an account by hand or by the automation
/// action "start_playbook". Admins keep the list in the admin console; it is one JSON row in shared.app_settings (key
/// <see cref="Key"/>), like the #547 project templates. KEEP IN STEP with admin-frontend/src/components/PlaybooksCard.tsx.
/// </summary>
public sealed record Playbook(Guid Id, string Name, IReadOnlyList<PlaybookTask> Tasks)
{
    public const string Key = "account_playbooks";

    /// <summary>Who a task goes to: the account's SAM Support owner, CJT contact, Intelligence Analyst or L3 Escalation.</summary>
    public static readonly string[] Roles = ["SamSupport", "CjtContact", "IntelAnalyst", "L3Escalation"];

    public static IReadOnlyList<Playbook> Parse(string? json) => SettingList.Parse<Playbook>(json, Validate);

    public static async Task<IReadOnlyList<Playbook>> ReadAsync(SamSyncDbContext db, CancellationToken ct)
        => Parse(await SettingList.ReadAsync(db, Key, ct));

    public static string? Validate(IReadOnlyList<Playbook> playbooks)
    {
        if (playbooks.Count > 50) return "Keep it to 50 playbooks.";
        if (SettingList.NameError(playbooks.Select(p => (p.Id, (string?)p.Name)), "playbook") is { } error) return error;
        foreach (var p in playbooks)
        {
            if (p.Tasks is not { Count: > 0 and <= 50 }) return $"\"{p.Name}\" needs between 1 and 50 tasks.";
            if (p.Tasks.Any(k => string.IsNullOrWhiteSpace(k?.Name) || k.Name.Trim().Length > 200)) return $"Every task in \"{p.Name}\" needs a name of up to 200 characters.";
            if (p.Tasks.Any(k => k.DueDays is < 0 or > 365)) return $"Due days in \"{p.Name}\" must be between 0 and 365.";
            if (p.Tasks.Any(k => !Roles.Contains(k.AssignTo))) return $"Every task in \"{p.Name}\" needs one of these people: {string.Join(", ", Roles)}.";
        }
        return null;
    }
}

/// <summary>Issue #551: starting a playbook on an account, shared by the Sync account page and the automation engine.</summary>
public static class Playbooks
{
    public const string Done = "Completed";

    /// <summary>
    /// Adds the playbook's tasks to the account as consultancy tasks, each due its days after today. Refused while the same
    /// playbook is open on the account with a task still to do; a run whose tasks are all done is closed first. The unique
    /// index on open runs (db/131) settles two starts at once. Saves; with dryRun, only says what it would do.
    /// </summary>
    /// <returns>The summary, and whether it started (false: refused or dry run).</returns>
    public static async Task<(string Summary, bool Started)> StartAsync(SamSyncDbContext db, SharedAccount account, Playbook playbook,
        Guid? actorUserId, Guid? ruleId, string sourceApp, bool dryRun, CancellationToken ct)
    {
        var open = await db.AccountPlaybooks.FirstOrDefaultAsync(r => r.AccountId == account.Id && r.PlaybookId == playbook.Id && r.ClosedAt == null, ct);
        if (open is not null && !await IsFinishedAsync(db, open.Id, ct))
            return ($"\"{playbook.Name}\" is already running for {account.Name}.", false);
        var assignees = await AssigneesAsync(db, account.Id, ct);
        if (dryRun)
            return ($"Would start the playbook \"{playbook.Name}\" for {account.Name}: {string.Join("; ", playbook.Tasks.Select(t => t.Name.Trim()))}.", false);

        var now = DateTimeOffset.UtcNow;
        var today = new DateTimeOffset(LondonClock.Date(now).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);   // booked dates are saved as midnight UTC
        if (open is not null) open.ClosedAt = now;
        var run = new SamAccountPlaybook
        {
            Id = Guid.NewGuid(), AccountId = account.Id, PlaybookId = playbook.Id, PlaybookName = playbook.Name.Trim(),
            StartedAt = now, StartedByUserId = actorUserId, StartedByRuleId = ruleId
        };
        var added = new List<object> { run };
        db.AccountPlaybooks.Add(run);
        foreach (var t in playbook.Tasks)
        {
            var name = $"{t.Name.Trim()}: {account.Name}";
            var task = new SamConsultancyTask
            {
                Id = Guid.NewGuid(), PlaybookRunId = run.Id, TaskName = name.Length > 300 ? name[..300] : name,
                AssignedUserId = assignees.GetValueOrDefault(t.AssignTo) ?? assignees.GetValueOrDefault("SamSupport"),
                BookedAt = today.AddDays(t.DueDays), CreatedAt = now, CreatedByUserId = actorUserId, UpdatedAt = now, UpdatedByUserId = actorUserId
            };
            db.ConsultancyTasks.Add(task);
            added.Add(task);
        }
        var audit = new SharedAuditLog
        {
            Id = Guid.NewGuid(), ActorUserId = actorUserId, SourceApp = sourceApp, Action = "PlaybookStarted", EntitySchema = "samsync",
            EntityTable = "account_playbooks", EntityId = run.Id, OccurredAt = now,
            DiffJson = JsonSerializer.Serialize(new { accountId = account.Id, playbookId = playbook.Id, playbook = run.PlaybookName, ruleId, tasks = playbook.Tasks.Count })
        };
        db.AuditLogs.Add(audit);
        added.Add(audit);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Started at the same moment by someone else: leave the context as it was
            foreach (var entity in added) db.Entry(entity).State = EntityState.Detached;
            if (open is not null) await db.Entry(open).ReloadAsync(ct);
            return ($"\"{playbook.Name}\" is already running for {account.Name}.", false);
        }
        return ($"Started the playbook \"{playbook.Name}\" for {account.Name} with {playbook.Tasks.Count} tasks.", true);
    }

    /// <summary>Every task done or deleted.</summary>
    public static async Task<bool> IsFinishedAsync(SamSyncDbContext db, Guid runId, CancellationToken ct)
        => !await db.ConsultancyTasks.AnyAsync(t => t.PlaybookRunId == runId && t.ArchivedAt == null && t.StatusCode != Done, ct);

    /// <summary>The account's people by <see cref="Playbook.Roles"/>, only those who are active and can be assigned work (#486).</summary>
    public static async Task<Dictionary<string, Guid?>> AssigneesAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
    {
        var p = await db.AccountProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.AccountId == accountId, ct);
        if (p is null) return [];
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null && u.CanBeAssigned).Select(u => new { u.Id, u.FullName, u.TeamName }).ToListAsync(ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var names = users.ToDictionary(u => u.Id, u => u.FullName);
        var takesTasks = users.Where(u => TeamWork.Allows(u.TeamName, TeamWork.Tasks)).Select(u => u.Id).ToHashSet();
        Guid? Pick(Guid? lookupId, Guid? userId)
            => Escalations.PersonOf(lookupId, userId, lookups, names).Id is { } id && takesTasks.Contains(id) ? id : null;
        return new()
        {
            ["SamSupport"] = Pick(p.SamSupportLookupId, p.SamSupportUserId),
            ["CjtContact"] = Pick(null, p.CjtContactUserId),
            ["IntelAnalyst"] = Pick(p.IntelAnalystLookupId, p.IntelAnalystUserId),
            ["L3Escalation"] = Pick(p.L3EscalationLookupId, p.L3EscalationUserId),
        };
    }
}
