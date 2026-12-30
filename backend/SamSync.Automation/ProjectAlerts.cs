using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>
/// Issues #781 and #782: the built-in "Project Time and Leaver Alerts" rule. It tells a project's CJT, its consultant and the SAM
/// Technical and Customer Journey Leads when it may run out of time or needs a new person: one notification per person and reason,
/// and once per time state and per person to replace (db/170). In the app only.
/// </summary>
public static class ProjectAlerts
{
    public const string JobKey = "consultancy.project_alerts";
    public const string TimeEvent = "samsync.consultancy.project_time", PeopleEvent = "samsync.consultancy.project_people";
    private const int Named = 5;

    // One transaction, so what was told and the note of it are kept together
    public static Task<(object Summary, bool PublishedNotification)> RunAsync(SamSyncDbContext db, IMessageBus bus, CancellationToken ct)
        => SowRules.InTransactionAsync(db, () => SendAsync(db, bus, ct), ct);

    private static async Task<(object, bool)> SendAsync(SamSyncDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var projects = await (from p in db.ConsultancyProjects
                              join a in db.Accounts on p.AccountId equals a.Id
                              where p.ArchivedAt == null && a.ArchivedAt == null && a.RetiredAt == null
                              select p).ToListAsync(ct);
        var ids = projects.Select(p => p.Id).ToList();
        var tasks = (await db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null && t.ProjectId != null && ids.Contains(t.ProjectId.Value)).ToListAsync(ct))
            .ToLookup(t => t.ProjectId!.Value, t => new TaskHours(t.EstimatedHours, t.ActualHours, t.StatusCode == SowRules.Completed));
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        bool Here(SharedUser u) => u.IsActive && u.ArchivedAt is null;
        var leads = users.Values.Where(u => Here(u) && u.AppRole == "Lead"
            && (TeamWork.Allows(u.TeamName, TeamWork.ProjectTasks) || TeamWork.Allows(u.TeamName, TeamWork.ProjectCjt))).Select(u => u.Id).ToList();

        var time = new List<(Guid To, SamConsultancyProject Project)>();
        var people = new List<(Guid To, SamConsultancyProject Project)>();
        foreach (var p in projects)
        {
            var consultant = p.ConsultantUserId is Guid c ? users.GetValueOrDefault(c) : null;
            var cjt = p.CjtUserId is Guid j ? users.GetValueOrDefault(j) : null;
            var consultantGone = ProjectTime.ReplaceReason(p, consultant, TeamWork.Projects).Length > 0;
            var cjtGone = ProjectTime.ReplaceReason(p, cjt, TeamWork.ProjectCjt).Length > 0;
            var state = ProjectTime.IsOpen(p.StatusCode) ? ProjectTime.Summary(p.SowRequired, p.EstimatedHours, tasks[p.Id].ToList()).State : "";

            // What has cleared is forgotten, so it is told again if it comes back
            if (state is not (ProjectTime.AtRisk or ProjectTime.Over)) p.TimeAlerted = "";
            if (!consultantGone) p.ConsultantAlertedUserId = null;
            if (!cjtGone) p.CjtAlertedUserId = null;

            var to = new[] { cjtGone ? null : p.CjtUserId, consultantGone ? null : p.ConsultantUserId }.OfType<Guid>()
                .Where(id => users.TryGetValue(id, out var u) && Here(u))
                .Concat(leads.Where(id => !(consultantGone && id == p.ConsultantUserId) && !(cjtGone && id == p.CjtUserId)))
                .Distinct().ToList();
            if (to.Count == 0) continue;

            if ((state == ProjectTime.AtRisk && p.TimeAlerted.Length == 0) || (state == ProjectTime.Over && p.TimeAlerted != ProjectTime.Over))
            {
                p.TimeAlerted = state;
                time.AddRange(to.Select(id => (id, p)));
            }
            if ((consultantGone && p.ConsultantAlertedUserId != p.ConsultantUserId) || (cjtGone && p.CjtAlertedUserId != p.CjtUserId))
            {
                if (consultantGone) p.ConsultantAlertedUserId = p.ConsultantUserId;
                if (cjtGone) p.CjtAlertedUserId = p.CjtUserId;
                people.AddRange(to.Select(id => (id, p)));
            }
        }

        var sent = 0;
        async Task Send(List<(Guid To, SamConsultancyProject Project)> found, string eventType, string one, string many, string flag)
        {
            foreach (var person in found.GroupBy(x => x.To, x => x.Project))
            {
                var list = person.OrderBy(p => p.ProjectName, StringComparer.OrdinalIgnoreCase).ToList();
                var more = list.Count > Named ? $" and {list.Count - Named} more" : "";
                await bus.PublishAsync("samsync", eventType, new
                {
                    recipientUserId = person.Key,
                    channels = new[] { "in_app" },
                    title = list.Count == 1 ? $"1 project {one}" : $"{list.Count} projects {many}",
                    message = $"{string.Join(", ", list.Take(Named).Select(p => p.ProjectName))}{more}.",
                    deepLinkUrl = list.Count == 1 ? $"/consultancy/{list[0].Id}" : $"/consultancy?flag={flag}",
                }, ct: ct);
                sent++;
            }
        }
        await Send(time, TimeEvent, "may run out of time", "may run out of time", "time");
        await Send(people, PeopleEvent, "needs a new consultant or CJT", "need a new consultant or CJT", "people");
        await db.SaveChangesAsync(ct);
        return (new { projects = projects.Count, sent }, sent > 0);
    }
}
