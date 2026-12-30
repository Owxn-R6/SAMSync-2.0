using System.Text.Json;

namespace SamSyncOrbit.SharedData;

/// <param name="Locked">Urgent: always on, sent at once, and never left to the daily digest.</param>
public sealed record NotificationType(string Key, string Label, bool Locked = false);

/// <summary>
/// Issue #660: the kinds of notification the system raises, by event type. An event type not listed here (password resets,
/// digests, the test event) can't be switched off. A new kind of notification needs a line here to be optional.
/// </summary>
public static class NotificationTypes
{
    public static readonly IReadOnlyList<NotificationType> All =
    [
        new("samsync.escalation.lead", "Cases escalated to you (past their response limit)", Locked: true),
        new("samsync.automation.escalated", "Escalations to you from automation rules", Locked: true),
        new("samsync.server.health_alert", "Server health alerts", Locked: true),
        new("samsync.stakeholder.at_risk", "Champions and decision makers at risk"),
        new("samsync.renewal.decision_due", "Renewal decisions due"),
        new("samsync.renewal.expired", "Expired renewals"),
        new("samsync.contract.hours_low", "Contract hours running low"),
        new("samsync.usage.anomaly", "Unusual device or licence changes"),
        new("samsync.account_plan.qbr_due", "Business reviews due"),
        new("samsync.account_plan.review_due", "Account plan actions due for review"),
        new("samsync.account_plan.qbr_pack_ready", "Business review packs ready"),
        new("samsync.vendor_audit.milestone_overdue", "Overdue vendor audit milestones"),
        new("samsync.consultancy.project_created", "New consultancy projects"),
        new("samsync.consultancy.tasks_spawned", "Consultancy tasks created"),
        new("samsync.consultancy.chaser", "Consultancy chaser summary"),
        new("samsync.consultancy.project_time", "Projects that may run out of time"),
        new("samsync.consultancy.project_people", "Projects that need a new consultant or CJT"),
        new("samsync.account.created", "New customers"),
        new("samsync.automation.rule_triggered", "Automation rule notifications"),
        new("samsync.automation.playbook_unowned", "Playbook tasks that need an owner"),
        new("samsync.automation.email", "Automation rule emails"),
        new("automation.connector.circuit_opened", "Connections switched off after failures", Locked: true),
        new("AccessRequestSubmitted", "Access requests", Locked: true),
        new("samsync.admin.announcement", "Announcements from admins"),
        new("samsync.admin.direct", "Messages from admins"),
    ];

    /// <summary>Issue #665: the automation rule that sends the daily digest.</summary>
    public const string DailyDigestJob = "digest.daily";

    public static bool IsUrgent(string eventType) => All.Any(t => t.Locked && t.Key == eventType);

    public static bool CanMute(string eventType) => All.Any(t => !t.Locked && t.Key == eventType);

    /// <summary>The saved list of switched-off types. Anything unreadable mutes nothing.</summary>
    public static IReadOnlyList<string> ParseMuted(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(json ?? "[]")?.Where(k => k is not null && CanMute(k)).ToArray() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static bool IsMuted(string? mutedJson, string eventType) => ParseMuted(mutedJson).Contains(eventType);
}
