using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>
/// Issue #292: the in-app "Then" actions that change the record a rule fired for. Each write is audited as source "automation"
/// with no user and the rule's id, which is how a rule's own changes are told apart (loop protection). A dry run reads only.
/// A rule's case change or note records no ServiceNow request; only "servicenow_case" does, and only onto the not sent list (#21).
/// </summary>
public static class RuleActions
{
    public const string Source = "automation";

    private sealed record Target(SharedCase? Case, SharedAccount Account, string Label, string Link);

    /// <returns>What was done, or with dryRun what would be done.</returns>
    public static async Task<(string Summary, bool Notified)> RunAsync(
        SamSyncDbContext db, IMessageBus bus, PlatformAutomationRule rule, JsonElement action, RuleSubject? subject, bool dryRun, CancellationToken ct)
    {
        var type = Text(action, "type")?.ToLowerInvariant() ?? "";
        if (subject is null)
        {
            if (dryRun) return (Describe(type, action), false);
            throw new InvalidOperationException($"'{type}' needs the record that starts the rule.");
        }
        if (await LoadAsync(db, subject, ct) is not { } target) return ("Skipped: the record no longer exists.", false);

        var now = DateTimeOffset.UtcNow;
        var would = dryRun ? "Would " : "";
        void Audit(string what, string schema, string table, Guid id, object detail) => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(), SourceApp = Source, Action = what, EntitySchema = schema, EntityTable = table, EntityId = id,
            DiffJson = JsonSerializer.Serialize(new { ruleId = rule.Id, ruleName = rule.Name, detail }), OccurredAt = now
        });

        switch (type)
        {
            case "create_task":
            {
                var who = Text(action, "assignTo") ?? "owner";
                var assignee = who == "owner" ? await OwnerAsync(db, target, ct)
                    : Guid.TryParse(who, out var id) ? await ActiveUserAsync(db, id, ct) : null;
                // Somebody who has moved to a team that doesn't take tasks isn't given one
                if (assignee is not null && !TeamWork.Allows(assignee.TeamName, TeamWork.Tasks)) assignee = null;
                var name = Cut($"{Text(action, "title") ?? rule.Name}: {target.Label}", 300);
                var summary = $"{(dryRun ? "Would create" : "Created")} the task '{name}' for {assignee?.FullName ?? "nobody"}.";
                if (dryRun) return (summary, false);
                var task = new SamConsultancyTask
                {
                    Id = Guid.NewGuid(), TaskName = name, AssignedUserId = assignee?.Id, CreatedAt = now, UpdatedAt = now
                };
                db.ConsultancyTasks.Add(task);
                Audit("TaskCreated", "samsync", "consultancy_tasks", task.Id, new { task.TaskName, task.AssignedUserId });
                await db.SaveChangesAsync(ct);
                return (summary, false);
            }
            case "start_playbook":
            {
                // The playbooks are one app setting; a rule naming one since removed does nothing
                var playbook = Guid.TryParse(Text(action, "playbookId"), out var playbookId)
                    ? (await Playbook.ReadAsync(db, ct)).FirstOrDefault(p => p.Id == playbookId) : null;
                if (playbook is null) return ("Skipped: that playbook no longer exists.", false);
                var (summary, started) = await Playbooks.StartAsync(db, target.Account, playbook, null, rule.Id, Source, dryRun, ct);
                if (!started) return (dryRun ? summary : $"Nothing to do: {summary}", false);
                // Owner decision (#656): a task goes to the SAM Support owner; with nobody to give it to, the Leads are told
                var runs = db.AccountPlaybooks.Where(r => r.AccountId == target.Account.Id && r.PlaybookId == playbook.Id && r.ClosedAt == null).Select(r => (Guid?)r.Id);
                var unowned = await db.ConsultancyTasks.CountAsync(t => t.AssignedUserId == null && runs.Contains(t.PlaybookRunId), ct);
                if (unowned == 0) return (summary, false);
                await bus.PublishAsync(rule.TargetApp, "samsync.automation.playbook_unowned", new
                {
                    recipientRoles = new[] { "Lead" },
                    title = $"Playbook tasks need an owner: {target.Account.Name}",
                    message = $"The rule '{rule.Name}' started \"{playbook.Name}\". {unowned} of its tasks have no owner because nobody in the role each task is for can take them.",
                    deepLinkUrl = $"/accounts/{target.Account.Id}",
                    causedByRuleId = rule.Id
                }, ct: ct);
                return ($"{summary} Told the Leads that {unowned} have no owner.", true);
            }
            case "set_field":
            {
                if (target.Case is not { } c) return ("Skipped: only a case's fields can be set.", false);
                var field = Text(action, "field") ?? "";
                var value = Text(action, "value");
                // Checked again here: the saved JSON may predate a change to the allow-list
                if (!RuleValidation.CaseFields.TryGetValue(field, out var allowed) || value is null
                    || (allowed is not null && !allowed.Contains(value)))
                    return ($"Skipped: '{field}' = '{value}' is not allowed.", false);
                Guid userId = default;
                if (field == "assignedUserId" && (!Guid.TryParse(value, out userId) || await ActiveUserAsync(db, userId, ct) is not { } person
                    || (c.AssignedUserId != userId && !TeamWork.Allows(person.TeamName, TeamWork.Cases))))
                    return ("Skipped: that person is not an active user who takes cases.", false);
                var from = field switch { "assignedUserId" => c.AssignedUserId?.ToString(), "priority" => c.Priority, _ => c.State };
                if (from == value) return ($"Nothing to do: {target.Label} already has {field} {value}.", false);
                if (dryRun) return ($"Would set {field} on {target.Label} from '{from}' to '{value}'.", false);
                if (field == "assignedUserId") c.AssignedUserId = userId;
                else if (field == "priority") c.Priority = value;
                else
                {
                    // As the case page does
                    c.State = value;
                    c.IsActive = SharedCase.ActiveFor(value, c.IsActive);
                    if (value == "Resolved") c.ResolvedAt ??= now;
                    if (value == "Closed") c.ClosedAt ??= now;
                }
                c.UpdatedAt = now;
                c.UpdatedByUserId = null;
                Audit("CaseUpdated", "shared", "cases", c.Id, new { field, from, to = value });
                await db.SaveChangesAsync(ct);
                return ($"Set {field} on {target.Label} from '{from}' to '{value}'.", false);
            }
            case "add_note":
            {
                var body = Cut(Text(action, "body") ?? "", 4000);
                if (dryRun) return ($"Would add a note to {target.Label}: {body}", false);
                var note = new SharedTimelineNote
                {
                    Id = Guid.NewGuid(), EntityType = target.Case is null ? "Account" : "Case", EntityId = target.Case?.Id ?? target.Account.Id,
                    SourceApp = Source, Body = body, CreatedAt = now, UpdatedAt = now
                };
                db.TimelineNotes.Add(note);
                Audit("NoteAdded", "shared", "timeline_notes", note.Id, new { note.EntityType, note.EntityId });
                await db.SaveChangesAsync(ct);
                return ($"Added a note to {target.Label}.", false);
            }
            case "escalate":
            {
                var reason = Text(action, "reason");
                if (dryRun) return ($"Would escalate {target.Label} to the Leads{(reason is null ? "" : $": {reason}")}.", false);
                // The same audit row the escalation check writes, so the Leads' escalation list shows it
                var (schema, table) = target.Case is null ? ("samsync", "account_profiles") : ("shared", "cases");
                Audit(Escalations.LeadNotified, schema, table, target.Case?.Id ?? target.Account.Id, new { reason });
                await bus.PublishAsync(rule.TargetApp, "samsync.automation.escalated", new
                {
                    recipientRoles = new[] { "Lead" },
                    title = $"Escalated: {target.Label}",
                    message = reason ?? $"Escalated by the rule '{rule.Name}'.",
                    deepLinkUrl = target.Link,
                    causedByRuleId = rule.Id
                }, ct: ct);
                return ($"Escalated {target.Label} to the Leads.", true);
            }
            case "flag_hot":
            {
                var account = target.Account;
                var profile = await db.AccountProfiles.FirstOrDefaultAsync(p => p.AccountId == account.Id, ct);
                if (profile?.IsHotCustomer == true) return ($"Nothing to do: {account.Name} is already HOT.", false);
                var reason = Text(action, "reason") ?? $"Flagged by the rule '{rule.Name}'.";
                if (dryRun) return ($"Would make {account.Name} HOT: {reason}", false);
                if (profile is null)
                {
                    profile = new SamAccountProfile { AccountId = account.Id, CreatedAt = now };
                    db.AccountProfiles.Add(profile);
                }
                profile.IsHotCustomer = true;
                profile.UpdatedAt = now;
                profile.UpdatedByUserId = null;
                // As the account page does: a HOT flag opens a spell in the HOT history
                if (!await db.HotCustomerPeriods.AnyAsync(h => h.AccountId == account.Id && h.EndedAt == null, ct))
                {
                    var spell = new SamHotCustomerPeriod
                    {
                        Id = Guid.NewGuid(), AccountId = account.Id, StartedAt = now, LevelAtStart = profile.HotLevelCode, Reason = reason, CreatedAt = now
                    };
                    db.HotCustomerPeriods.Add(spell);
                    Audit("HotCustomerActivated", "samsync", "hot_customer_periods", spell.Id, new { accountId = account.Id, reason });
                }
                await db.SaveChangesAsync(ct);
                return ($"Made {account.Name} HOT.", false);
            }
            case "servicenow_case":
            {
                var title = Cut(Text(action, "title") ?? rule.Name, 160);
                if (dryRun) return ($"Would put a ServiceNow case request for {target.Label} on the not sent list: {title}. Nothing is sent to ServiceNow.", false);
                if (!db.Database.IsRelational()) throw new InvalidOperationException("ServiceNow case requests need the database.");
                // One request per rule and record: the rule firing again for it updates the request while it is unsent
                var issue = $"rule|{rule.Id:N}|{target.Case?.Id ?? target.Account.Id:N}";
                // The same field names as the health check's and ORBIT's requests; ServiceNow has no raised_by or raised_at
                var fields = new Dictionary<string, string>
                {
                    ["short_description"] = title,
                    ["comments"] = Cut(Text(action, "message") ?? "", 4000),
                    ["priority"] = Text(action, "priority") is { } p ? p[1..] : "",
                    ["work_notes"] = $"From the automation rule \"{rule.Name}\" for {target.Label}.",
                    ["correlation_id"] = "SAMSYNC|" + issue,
                    ["raised_by"] = $"Automation rule: {rule.Name}",
                    ["raised_at"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                };
                // The shared function picks the connection and ids and only ever writes 'NotSent' (db/070, db/080)
                Guid jobId;
                try
                {
                    jobId = (await db.Database
                        .SqlQuery<Guid>($"SELECT platform.record_servicenow_case_request({Source}, {target.Account.Name}, {issue}, {JsonSerializer.Serialize(fields)}::jsonb) AS \"Value\"")
                        .ToListAsync(ct)).Single();
                }
                // P0001 is the function's own message, written to be read (no ServiceNow connection yet)
                catch (Exception e) when ((e as PostgresException ?? e.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.RaiseException } pg)
                {
                    return ($"Skipped the ServiceNow case request: {pg.MessageText}", false);
                }
                Audit("ServiceNowCaseRequested", "platform", "outbound_sync_jobs", jobId, new { title, status = "NotSent" });
                await db.SaveChangesAsync(ct);
                return ($"Put a ServiceNow case request for {target.Label} on the not sent list: {title}. Nothing was sent.", false);
            }
            default:
                return ($"{would}Skip the unknown action '{type}'.", false);
        }
    }

    /// <summary>Who owns the record: the case's assignee, else the customer's SAM Support owner. Null when nobody active does.</summary>
    public static async Task<SharedUser?> OwnerOfAsync(SamSyncDbContext db, RuleSubject subject, CancellationToken ct)
        => await LoadAsync(db, subject, ct) is { } target ? await OwnerAsync(db, target, ct) : null;

    private static async Task<SharedUser?> OwnerAsync(SamSyncDbContext db, Target target, CancellationToken ct)
    {
        if (target.Case?.AssignedUserId is { } assigned && await ActiveUserAsync(db, assigned, ct) is { } user) return user;
        var profile = await db.AccountProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AccountId == target.Account.Id, ct);
        if (profile is null) return null;
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        return Escalations.OwnerOf(profile, lookups, users).Id is { } owner ? await ActiveUserAsync(db, owner, ct) : null;
    }

    private static Task<SharedUser?> ActiveUserAsync(SamSyncDbContext db, Guid id, CancellationToken ct)
        => db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.IsActive && u.ArchivedAt == null, ct);

    private static async Task<Target?> LoadAsync(SamSyncDbContext db, RuleSubject subject, CancellationToken ct)
    {
        SharedCase? found = null;
        var accountId = subject.AccountId;
        if (subject.Entity.Equals("Case", StringComparison.OrdinalIgnoreCase))
        {
            found = await db.Cases.FirstOrDefaultAsync(c => c.Id == subject.Id && c.ArchivedAt == null, ct);
            if (found is null) return null;
            accountId = found.AccountId;
        }
        else if (subject.Entity.Equals("Account", StringComparison.OrdinalIgnoreCase))
        {
            accountId = subject.Id;
        }
        // Retired customers are kept only for reporting: rules leave them alone
        var account = accountId is { } a ? await db.Accounts.FirstOrDefaultAsync(x => x.Id == a && x.ArchivedAt == null && x.RetiredAt == null, ct) : null;
        if (account is null) return null;
        return found is null
            ? new Target(null, account, account.Name, $"/accounts/{account.Id}")
            : new Target(found, account, $"{account.Name} case {found.CaseNumber}".TrimEnd(), $"/cases/{found.Id}");
    }

    /// <summary>The dry run of a record action when there is no record to try it on.</summary>
    private static string Describe(string type, JsonElement action) => type switch
    {
        "create_task" => $"Would create the task '{Text(action, "title")}' for the record that starts the rule, assigned to {(Text(action, "assignTo") is null or "owner" ? "its owner" : "the chosen person")}.",
        "set_field" => $"Would set the case's {Text(action, "field")} to '{Text(action, "value")}'.",
        "add_note" => $"Would add a note to the record that starts the rule: {Text(action, "body")}",
        "escalate" => "Would escalate the record that starts the rule to the Leads.",
        "flag_hot" => "Would make the record's customer HOT (if not already).",
        "start_playbook" => "Would start the chosen playbook for the record's customer, unless it is already running there.",
        "servicenow_case" => $"Would put a ServiceNow case request '{Text(action, "title")}' for the record that starts the rule on the not sent list. Nothing is sent to ServiceNow.",
        _ => $"Would skip the unknown action '{type}'."
    };

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;

    private static string? Text(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim() : null;
}
