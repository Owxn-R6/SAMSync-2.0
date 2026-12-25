using System.Text.Json;

namespace SamSyncOrbit.SharedData.Automation;

/// <summary>Issue #292: server-side checks for a saved or tested rule, shared by the engine and the Admin API.</summary>
public static class RuleValidation
{
    private static readonly string[] Roles = ["Admin", "Lead", "Consultant", "Support", "CJT", "ReadOnly"];

    /// <summary>Actions that change the record the rule fired for, so they need a trigger that has one (an app event).</summary>
    public static readonly string[] RecordActions = ["create_task", "set_field", "add_note", "escalate", "flag_hot", "servicenow_case", "start_playbook"];

    /// <summary>The case fields a rule may set, with the values each takes (null: an active user's id). KEEP IN STEP: CASE_FIELDS in admin-frontend/src/utils/ruleBuilder.ts.</summary>
    public static readonly IReadOnlyDictionary<string, string[]?> CaseFields = new Dictionary<string, string[]?>
    {
        ["priority"] = ["P1", "P2", "P3", "P4"],
        ["state"] = ["Open", "Awaiting Customer", "Resolved", "Closed"],
        ["assignedUserId"] = null
    };

    /// <param name="hasRecord">The trigger hands the rule a record (an app event), so record actions and "notify the owner" can run.</param>
    /// <param name="eventType">Issue #30: the event an event rule starts from; null for every other rule. An event rule has a record.</param>
    public static string? Validate(string? name, string? conditionsJson, string? actionsJson, string? scheduleCron, bool isBuiltInEscalation = false, bool isInbound = false, bool hasRecord = false,
        string? eventType = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120)
            return "Rule name is required and must be 120 characters or fewer.";
        if (!string.IsNullOrWhiteSpace(scheduleCron) && (scheduleCron.Length > 100 || CronSchedule.TryParse(scheduleCron) is null))
            return "The cron expression must have five valid fields: minute hour day month weekday.";

        using var conditions = Parse(conditionsJson, "{}");
        if (conditions?.RootElement.ValueKind != JsonValueKind.Object) return "ConditionsJson must be a valid JSON object.";
        using var actions = Parse(actionsJson, "[]");
        if (actions?.RootElement.ValueKind != JsonValueKind.Array) return "ActionsJson must be a valid JSON array.";
        if (actions.RootElement.GetArrayLength() > 10) return "A rule can have at most 10 actions.";

        var isEvent = eventType is not null;
        hasRecord |= isEvent;
        if (isEvent && !AppEvents.Fields.ContainsKey(eventType!)) return "Choose which event starts the rule.";

        var recordFields = new List<IReadOnlyDictionary<string, RuleFilter.Kind>>();
        if (isBuiltInEscalation) recordFields.Add(RuleFilter.Escalation);
        if (isEvent) recordFields.Add(AppEvents.Fields[eventType!]);
        if (isInbound) recordFields.Add(InboundPayload.Fields(InboundPayload.Sample(conditionsJson)));
        foreach (var action in actions.RootElement.EnumerateArray())
        {
            if (isInbound && (action.ValueKind != JsonValueKind.Object || Text(action, "type")?.ToLowerInvariant() is not ("notify" or "send_email" or "call_webhook")))
                return "A rule started by an API call can only notify, email or call a webhook.";
            if (action.ValueKind != JsonValueKind.Object) return "Each action must be an object.";
            var type = Text(action, "type")?.ToLowerInvariant();
            if (isEvent && type is "mark_expired_renewals" or "spawn_tasks" or "project_chaser" or "project_closer" or "sync_watermark")
                return "That action works on all records at once, so an event cannot start it.";
            if (!hasRecord && RecordActions.Contains(type))
                return $"'{type}' works on the record that starts the rule, so the rule needs an app event trigger.";
            switch (type)
            {
                case "mark_expired_renewals":
                    recordFields.Add(RuleFilter.Renewal);
                    break;
                case "spawn_tasks" or "project_chaser" or "project_closer":
                    recordFields.Add(RuleFilter.Project);
                    break;
                case "sync_watermark":
                    if (Text(action, "integrationName") is { Length: > 100 }) return "The integration name must be 100 characters or fewer.";
                    break;
                case "notify" or "send_email":
                    if (ValidateNotify(action, hasRecord) is { } error) return error;
                    break;
                case "call_webhook":
                    if (!Guid.TryParse(Text(action, "connectionId"), out _)) return "Pick the webhook connection to call.";
                    if (Text(action, "message") is { Length: > 2000 }) return "The webhook message must be 2000 characters or fewer.";
                    break;
                case "servicenow_case":
                    // Owner decision (#21): the request goes on the not sent list and is never sent from here
                    if (Text(action, "title") is not { Length: > 0 and <= 160 }) return "The ServiceNow case needs a short description of 160 characters or fewer.";
                    if (Text(action, "message") is { Length: > 4000 }) return "The ServiceNow case details must be 4000 characters or fewer.";
                    if (Text(action, "priority") is { } priority && !CaseFields["priority"]!.Contains(priority)) return "The ServiceNow case priority must be P1, P2, P3 or P4.";
                    break;
                case "create_task":
                    if (Text(action, "title") is not { Length: > 0 and <= 200 }) return "The task needs a title of 200 characters or fewer.";
                    if (Text(action, "assignTo") is { } who && who != "owner" && !Guid.TryParse(who, out _)) return "Assign the task to the owner or a person.";
                    break;
                case "start_playbook":
                    // Checked again when it runs: the Admin may remove the playbook after saving the rule
                    if (!Guid.TryParse(Text(action, "playbookId"), out _)) return "Pick the playbook to start.";
                    break;
                case "set_field":
                    if (Text(action, "field") is not { } field || !CaseFields.TryGetValue(field, out var allowed))
                        return $"Rules can only set these case fields: {string.Join(", ", CaseFields.Keys)}.";
                    if (Text(action, "value") is not { } value || (allowed is null ? !Guid.TryParse(value, out _) : !allowed.Contains(value)))
                        return $"That is not a value the case field '{field}' takes.";
                    break;
                case "add_note":
                    if (Text(action, "body") is not { Length: > 0 and <= 4000 }) return "The note needs text of 4000 characters or fewer.";
                    break;
                case "escalate" or "flag_hot":
                    if (Text(action, "reason") is { Length: > 500 }) return "The reason must be 500 characters or fewer.";
                    break;
                default:
                    return $"'{Text(action, "type")}' is not an action the engine knows.";
            }
        }

        foreach (var prop in conditions.RootElement.EnumerateObject())
        {
            var value = prop.Value;
            var valid = prop.Name.ToLowerInvariant() switch
            {
                "sample" => isInbound && prop.Name == "sample" && value.ValueKind == JsonValueKind.Object && value.GetRawText().Length <= 20_000,
                "includeaccountrollup" or "onlychargeable" or "onlymissingtasks" or "worktype" or "casestaledays" or "hotnotedays"
                    or "escalateafterdays" or "renewaldays" when isInbound || isEvent => false,
                "includeaccountrollup" or "onlychargeable" or "onlymissingtasks" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "worktype" => value.ValueKind == JsonValueKind.String,
                "casestaledays" or "hotnotedays" or "escalateafterdays" =>
                    value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var days) && days is >= 1 and <= 3650,
                "renewaldays" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var window) && window is >= 1 and <= 730,
                "filter" => true,
                _ => false
            };
            if (!valid) return $"'{prop.Name}' is not a condition the engine knows, or its value is wrong.";
            if (!prop.Name.Equals("filter", StringComparison.OrdinalIgnoreCase)) continue;
            if (recordFields.Count == 0) return "These actions do not work on records, so they cannot be filtered.";
            foreach (var fields in recordFields)
            {
                if (RuleFilter.Validate(value, fields) is { } error) return error;
            }
        }
        return null;
    }

    private static string? ValidateNotify(JsonElement action, bool hasRecord)
    {
        if (Text(action, "title") is { Length: > 200 }) return "The notification title must be 200 characters or fewer.";
        if (Text(action, "message") is { Length: > 2000 }) return "The notification message must be 2000 characters or fewer.";
        var audience = Text(action, "audience")?.ToLowerInvariant();
        if (audience is not (null or "all" or "roles" or "user" or "owner")) return "Notify 'roles', 'all', 'user' or 'owner'.";
        if (audience == "user" && !Guid.TryParse(Text(action, "userId"), out _)) return "Pick the person to notify.";
        if (audience == "owner" && !hasRecord) return "Only a rule started by an app event has a record whose owner can be notified.";
        // In-app links only: a rule must not be able to send people to an outside site
        if (Text(action, "deepLinkUrl") is { Length: > 0 } link && (!link.StartsWith('/') || link.StartsWith("//") || link.Contains('\\')))
            return "The notification link must be a page in the app, starting with '/'.";
        if (action.TryGetProperty("roles", out var roles)
            && (roles.ValueKind != JsonValueKind.Array
                || roles.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.String || !Roles.Contains(r.GetString()))))
            return "Notification roles must be existing roles.";
        return null;
    }

    private static JsonDocument? Parse(string? raw, string fallback)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? fallback : raw); }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
