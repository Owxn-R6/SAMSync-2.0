using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

public sealed record PreviewStep(string Action, string Summary, IReadOnlyList<string> Items);

/// <summary>Issue #292: the test run. Reads only; it never saves, publishes or records a run.</summary>
public static class RulePreview
{
    private const int Shown = 20;

    /// <param name="record">Issue #30: for an event rule, the record to try it on.</param>
    public static async Task<IReadOnlyList<PreviewStep>> RunAsync(SamSyncDbContext db, PlatformAutomationRule rule, CancellationToken ct,
        RuleSubject? subject = null, RuleRecord? record = null)
    {
        subject ??= record?.Subject;
        var steps = new List<PreviewStep>();
        var names = await RuleRecords.AccountNamesAsync(db, ct);
        string Customer(Guid id) => names.GetValueOrDefault(id, "Unknown customer");
        void Add(string action, string summary, IEnumerable<string>? items = null)
            => steps.Add(new(action, summary, items?.Take(Shown).ToList() ?? []));

        // Built-in rules run by job key, whatever their actions say
        if (rule.IsBuiltIn && rule.JobKey == Escalations.JobKey)
        {
            // From the responses already stored: a preview doesn't read ServiceNow
            var (overdue, due) = await RuleRecords.EscalationsAsync(db, rule.ConditionsJson, DateTimeOffset.UtcNow, ct);
            Add("escalations", $"{overdue.Count} case(s) past their limit: would tell the Leads about {due.Count}.",
                due.Select(i => $"{i.AccountName}: {i.Title} ({i.HoursQuiet:0.#} of {i.LimitHours:0.#} working hours, {i.OwnerName})"));
            return steps;
        }

        if (rule.IsBuiltIn && rule.JobKey == WeeklyDigest.JobKey)
        {
            var digests = await WeeklyDigest.BuildForRuleAsync(db, rule.ConditionsJson, DateTimeOffset.UtcNow, ct);
            var people = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
            Add("digest", $"Would send a digest to {digests.Count} owner(s).",
                digests.Select(d => $"{people[d.UserId]}: {WeeklyDigest.Summary(d)}").Order());
            return steps;
        }

        if (rule.IsBuiltIn && rule.JobKey == NotificationTypes.DailyDigestJob)
        {
            var digests = await DailyDigest.BuildAsync(db, DateTimeOffset.UtcNow, ct);
            var people = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
            Add("digest", $"{digests.Count} person(s) have something for today's digest.",
                digests.Select(d => $"{people[d.UserId]}: {WeeklyDigest.Summary(d)}").Order());
            return steps;
        }

        if (rule.IsBuiltIn && rule.JobKey == StakeholderAlerts.JobKey)
        {
            var alerts = await StakeholderAlerts.FindAsync(db, DateTimeOffset.UtcNow, ct);
            Add("stakeholders", $"Would alert owners about {alerts.Count} champion(s) or decision maker(s).", alerts.Select(a => a.Message));
            return steps;
        }

        var actionsJson = string.IsNullOrWhiteSpace(rule.ActionsJson) ? "[]" : rule.ActionsJson;
        // An API call rule is tried against its pasted sample payload
        if (rule.TriggerType == InboundPayload.Trigger)
        {
            var sample = InboundPayload.Sample(rule.ConditionsJson);
            if (!RuleFilter.Matches(RuleFilter.Read(rule.ConditionsJson), InboundPayload.Fields(sample), InboundPayload.Values(sample)))
            {
                Add("conditions", "The sample payload does not match the conditions: nothing would happen.");
                return steps;
            }
            actionsJson = InboundPayload.Render(actionsJson, sample);
        }
        if (rule.TriggerType == AppEvents.Trigger && RuleFilter.Read(rule.ConditionsJson) is { } filter)
        {
            if (record is null)
            {
                Add("conditions", "Each event is checked against the conditions. Pick a record to try them.");
            }
            else if (!RuleFilter.Matches(filter, AppEvents.Fields[record.EventType], record.Values))
            {
                Add("conditions", "This record does not match the conditions: nothing would happen.");
                return steps;
            }
        }
        if (record is not null) actionsJson = InboundPayload.Render(actionsJson, record.Values);
        using var doc = JsonDocument.Parse(actionsJson);
        foreach (var action in doc.RootElement.EnumerateArray())
        {
            var type = Text(action, "type")?.ToLowerInvariant() ?? "notify";
            // A built-in's "notify" entry is only a label: its job sends its own message
            if (rule.IsBuiltIn && type == "notify") continue;
            switch (type)
            {
                case "mark_expired_renewals":
                {
                    var due = await RuleRecords.DueRenewalsAsync(db, rule.ConditionsJson, ct);
                    Add(type, $"Would mark {due.Count} renewal(s) expired{(due.Count > 0 ? " and notify Admins and Leads" : "")}.",
                        due.Select(r => $"{Customer(r.AccountId)}: ended {r.EndDate:yyyy-MM-dd}"));
                    break;
                }
                case "spawn_tasks":
                {
                    var (_, toSeed) = await ScheduledAutomationWorker.ProjectsToSeedAsync(db, rule.ConditionsJson, ct);
                    var tasks = toSeed.Sum(p => ScheduledAutomationWorker.GetTaskTemplates(p.WorkTypeCode).Count);
                    Add(type, $"Would create {tasks} task(s) on {toSeed.Count} project(s).",
                        toSeed.Select(p => $"{Customer(p.AccountId)}: {p.ProjectName} ({p.WorkTypeCode})"));
                    break;
                }
                case "project_chaser":
                {
                    var projects = await RuleRecords.ProjectsAsync(db, rule.ConditionsJson, ct);
                    var (overdue, uninvoiced) = RuleRecords.Chase(projects, ScheduledAutomationWorker.OnlyChargeable(rule.ConditionsJson), DateTimeOffset.UtcNow);
                    Add(type, $"{overdue.Count} booked project(s) due or overdue, {uninvoiced.Count} awaiting invoicing{(overdue.Count + uninvoiced.Count > 0 ? ": would notify Admins, Leads and CJT" : ": would send nothing")}.",
                        overdue.Concat(uninvoiced).Select(p => $"{Customer(p.AccountId)}: {p.ProjectName}"));
                    break;
                }
                case "project_closer":
                {
                    var ready = RuleRecords.ReadyToClose(await RuleRecords.ProjectsAsync(db, rule.ConditionsJson, ct)).ToList();
                    Add(type, $"{ready.Count} project(s) ready to close: would note the count in the audit log.",
                        ready.Select(p => $"{Customer(p.AccountId)}: {p.ProjectName}"));
                    break;
                }
                case "notify":
                {
                    var roles = action.TryGetProperty("roles", out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0
                        ? string.Join(", ", r.EnumerateArray().Select(x => x.ToString()))
                        : "Admin, Lead";
                    var audience = Text(action, "audience")?.ToLowerInvariant() switch
                    {
                        "all" => "everyone",
                        "user" => Guid.TryParse(Text(action, "userId"), out var userId)
                            && await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct) is { } user ? user.FullName : "a person who no longer exists",
                        "owner" => subject is null ? "the record's owner"
                            : (await RuleActions.OwnerOfAsync(db, subject, ct))?.FullName ?? "nobody (the record has no owner)",
                        _ => roles
                    };
                    Add(type, $"Would notify {audience}: {Text(action, "title") ?? rule.Name}",
                        [Text(action, "message") ?? $"Automation rule '{rule.Name}' executed."]);
                    break;
                }
                case "create_task" or "set_field" or "add_note" or "escalate" or "flag_hot" or "servicenow_case" or "start_playbook":
                    // A dry run never publishes, so it needs no bus
                    Add(type, (await RuleActions.RunAsync(db, null!, rule, action, subject, dryRun: true, ct)).Summary);
                    break;
                case "send_email" or "call_webhook":
                    Add(type, (await RuleOutsideActions.RunAsync(db, null!, null, rule, Guid.Empty, action, subject, dryRun: true, ct)).Summary);
                    break;
                case "sync_watermark":
                    Add(type, "Would update a sync watermark.");
                    break;
                default:
                    Add(type, "Unknown action: would be skipped.");
                    break;
            }
        }
        return steps;
    }

    private static string? Text(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim() : null;
}
