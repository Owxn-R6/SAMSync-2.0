using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Services;

/// <summary>
/// A team move, or a person leaving: the open work they have, to hand to somebody else. Finished work is never listed, so never changed.
/// Changes are left in the context: the caller saves them with the team change, so both happen or neither does.
/// </summary>
public static class WorkHandover
{
    /// <summary>Who takes an item over. No <paramref name="ToUserId"/> leaves it where it is.</summary>
    public sealed record Choice(string Type, Guid Id, Guid? ToUserId);

    public sealed record Item(string Type, Guid Id, string Kind, string Label, string Schema, string Table, Action<SharedUser> Give);

    public static async Task<List<Item>> OpenWorkAsync(SamSyncDbContext db, Guid userId, CancellationToken ct)
    {
        var items = new List<Item>();
        var now = DateTimeOffset.UtcNow;
        // Retired customers are kept only for reporting, so their records are left alone
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.ArchivedAt == null && a.RetiredAt == null).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        string Name(Guid? accountId) => accountId is { } a ? accounts.GetValueOrDefault(a) ?? "" : "";
        bool Live(Guid? accountId) => accountId is null || accounts.ContainsKey(accountId.Value);
        void Add(string type, Guid id, string kind, string label, string table, Action<SharedUser> give, string schema = "samsync")
            => items.Add(new Item(type, id, kind, label, schema, table, give));

        var projects = await db.ConsultancyProjects.Where(p => p.ConsultantUserId == userId && p.ArchivedAt == null && p.StatusCode != "Completed" && p.StatusCode != "Cancelled").ToListAsync(ct);
        foreach (var p in projects.Where(p => Live(p.AccountId)))
            Add("project", p.Id, TeamWork.Projects, $"Project: {p.ProjectName} ({Name(p.AccountId)})", "consultancy_projects",
                to => { p.ConsultantUserId = to.Id; p.UpdatedAt = now; });

        var managed = await db.ConsultancyProjects.Where(p => p.CjtUserId == userId && p.ArchivedAt == null && p.StatusCode != "Completed" && p.StatusCode != "Cancelled").ToListAsync(ct);
        foreach (var p in managed.Where(p => Live(p.AccountId)))
            Add("projectCjt", p.Id, TeamWork.ProjectCjt, $"Project CJT: {p.ProjectName} ({Name(p.AccountId)})", "consultancy_projects",
                to => { p.CjtUserId = to.Id; p.UpdatedAt = now; });

        var tasks = await db.ConsultancyTasks.Where(t => t.AssignedUserId == userId && t.ArchivedAt == null && t.StatusCode != Playbooks.Done
            && !db.ConsultancyProjects.Any(p => p.Id == t.ProjectId && (p.ArchivedAt != null
                || db.Accounts.Any(a => a.Id == p.AccountId && (a.ArchivedAt != null || a.RetiredAt != null))))).ToListAsync(ct);
        foreach (var t in tasks)
            Add("task", t.Id, t.ProjectId is null ? TeamWork.Tasks : TeamWork.ProjectTasks, $"Task: {t.TaskName}", "consultancy_tasks", to => { t.AssignedUserId = to.Id; t.UpdatedAt = now; });

        var renewals = await db.AccountRenewals.Where(r => r.OwnerUserId == userId && r.Outcome == "Open").ToListAsync(ct);
        foreach (var r in renewals.Where(r => Live(r.AccountId)))
            Add("renewal", r.Id, TeamWork.Renewals, $"Renewal ending {r.EndDate:yyyy-MM-dd} ({Name(r.AccountId)})", "account_renewals",
                to => { r.OwnerUserId = to.Id; r.UpdatedAt = now; }, "shared");

        // A ServiceNow case's assignee belongs to ServiceNow: the next sync would put it back
        var cases = await db.Cases.Where(c => c.AssignedUserId == userId && c.ArchivedAt == null && c.IsActive
            && c.CaseSource != "ServiceNow" && c.ServicenowCaseId == null).ToListAsync(ct);
        foreach (var c in cases.Where(c => Live(c.AccountId)))
            Add("case", c.Id, TeamWork.Cases, $"Case {c.CaseNumber} ({Name(c.AccountId)})", "cases",
                to => { c.AssignedUserId = to.Id; c.UpdatedAt = now; }, "shared");

        // A person field holds a user, or an older name from a list, which counts when it's theirs (Escalations.PersonOf)
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        bool Theirs(Guid? lookupId, Guid? id) => Escalations.PersonOf(lookupId, id, lookups, users).Id == userId;
        foreach (var p in await db.AccountProfiles.Where(p => p.ArchivedAt == null).ToListAsync(ct))
        {
            if (!accounts.TryGetValue(p.AccountId, out var account)) continue;
            void Field(string type, string kind, string what, Action<Guid> set)
                => Add(type, p.AccountId, kind, $"{what} for {account}", "account_profiles", to => { set(to.Id); p.UpdatedAt = now; });
            if (Theirs(p.SamSupportLookupId, p.SamSupportUserId))
                Field("samSupport", TeamWork.SamSupport, "SAM support", to => (p.SamSupportUserId, p.SamSupportLookupId) = (to, null));
            if (Theirs(p.IntelAnalystLookupId, p.IntelAnalystUserId))
                Field("intelAnalyst", TeamWork.IntelAnalyst, "Intelligence analyst", to => (p.IntelAnalystUserId, p.IntelAnalystLookupId) = (to, null));
            if (Theirs(p.L3EscalationLookupId, p.L3EscalationUserId))
                Field("l3", TeamWork.L3, "L3 escalation", to => (p.L3EscalationUserId, p.L3EscalationLookupId) = (to, null));
            if (p.CjtContactUserId == userId)
                Field("cjtContact", TeamWork.CjtContact, "CJT contact", to => p.CjtContactUserId = to);
        }

        foreach (var plan in await db.AccountPlans.Where(p => p.QbrOwnerUserId == userId).ToListAsync(ct))
            if (accounts.TryGetValue(plan.AccountId, out var account))
                Add("qbr", plan.AccountId, TeamWork.AccountPlans, $"QBR owner for {account}", "account_plans", to => { plan.QbrOwnerUserId = to.Id; plan.UpdatedAt = now; });

        var planItems = await db.AccountPlanItems.Where(i => i.OwnerUserId == userId && i.ArchivedAt == null).ToListAsync(ct);
        foreach (var i in planItems.Where(i => Live(i.AccountId)))
            Add("planItem", i.Id, TeamWork.AccountPlans, $"{i.Kind}: {i.Title} ({Name(i.AccountId)})", "account_plan_items", to => { i.OwnerUserId = to.Id; i.UpdatedAt = now; });

        var savings = await db.AccountSavings.Where(s => s.OwnerUserId == userId && s.ArchivedAt == null && s.Status != "Realised" && s.Status != "Dropped").ToListAsync(ct);
        foreach (var s in savings.Where(s => Live(s.AccountId)))
            Add("saving", s.Id, TeamWork.AccountPlans, $"Saving: {s.Title} ({Name(s.AccountId)})", "account_savings", to => { s.OwnerUserId = to.Id; s.UpdatedAt = now; });

        foreach (var p in await db.Problems.Where(p => p.OwnerUserId == userId && p.ArchivedAt == null && p.Status != "Resolved").ToListAsync(ct))
            Add("problem", p.Id, TeamWork.Problems, $"Problem: {p.Title}", "problems", to => { p.OwnerUserId = to.Id; p.UpdatedAt = now; });

        var followUps = await db.AccountActivities.Where(a => a.FollowUpOwnerUserId == userId && a.ArchivedAt == null && !a.FollowUpDone && a.FollowUpDate != null).ToListAsync(ct);
        foreach (var a in followUps.Where(a => Live(a.AccountId)))
            Add("followUp", a.Id, TeamWork.FollowUps, $"Follow-up due {a.FollowUpDate:yyyy-MM-dd} ({Name(a.AccountId)})", "account_activities",
                to => { a.FollowUpOwnerUserId = to.Id; a.FollowUpOwner = to.FullName; a.UpdatedAt = now; });

        return items;
    }

    /// <summary>Everyone else who could be given work, before asking what their team does.</summary>
    public static Task<List<SharedUser>> PeopleAsync(SamSyncDbContext db, Guid userId, CancellationToken ct)
        => db.Users.AsNoTracking().Where(u => u.Id != userId && u.IsActive && u.ArchivedAt == null && u.CanBeAssigned)
            .OrderBy(u => u.FullName).ToListAsync(ct);

    /// <summary>
    /// Whether an item can stay with a person moving to <paramref name="team"/> without blocking the save: projects always can
    /// (they are flagged instead), and so can what the new team holds, or what nobody could take.
    /// </summary>
    public static bool CanLeave(string kind, string? team, IReadOnlyList<SharedUser> people)
        => kind is TeamWork.Projects or TeamWork.ProjectCjt || TeamWork.Allows(team, kind) || !people.Any(p => TeamWork.Allows(p.TeamName, kind));

    /// <summary>
    /// Makes the chosen handovers for a move to <paramref name="user"/>.TeamName, with an audit line each. Returns why not,
    /// when a choice isn't allowed or an item that can't be left has nobody chosen. When they are leaving, everything can be left.
    /// </summary>
    public static async Task<string?> ApplyAsync(SamSyncDbContext db, SharedUser user, string? fromTeam,
        IReadOnlyList<Choice> choices, Guid? actorId, CancellationToken ct, bool leaving = false)
    {
        var items = await OpenWorkAsync(db, user.Id, ct);
        var people = await PeopleAsync(db, user.Id, ct);
        var chosen = choices.Where(c => c.ToUserId != null).GroupBy(c => (c.Type, c.Id)).ToDictionary(g => g.Key, g => g.Last().ToUserId!.Value);
        if (chosen.Keys.Except(items.Select(i => (i.Type, i.Id))).Any()) return "The open work has changed. Check the handover again.";
        var now = DateTimeOffset.UtcNow;
        foreach (var item in items)
        {
            if (!chosen.TryGetValue((item.Type, item.Id), out var toId))
            {
                if (!leaving && !CanLeave(item.Kind, user.TeamName, people))
                    return $"{user.FullName} has open work the new team can't hold. Choose who takes it over: {item.Label}.";
                continue;
            }
            var to = people.FirstOrDefault(p => p.Id == toId);
            if (to is null || !TeamWork.Allows(to.TeamName, item.Kind)) return $"That person can't take over: {item.Label}.";
            item.Give(to);
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "admin", Action = "WorkHandedOver",
                EntitySchema = item.Schema, EntityTable = item.Table, EntityId = item.Id, OccurredAt = now,
                DiffJson = JsonSerializer.Serialize(new
                {
                    item = item.Label, field = item.Type, fromUserId = user.Id, from = user.FullName, toUserId = to.Id, to = to.FullName,
                    reason = leaving ? "Left" : "Team move", fromTeam, toTeam = user.TeamName
                })
            });
        }
        return null;
    }
}
