using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>The "QBR Pack Ready" rule's conditions: this many days before the QBR is due.</summary>
public sealed record QbrPackSettings(int DaysBefore = AccountPlans.ReminderDays);

/// <summary>
/// Issue #554: a built-in rule, off until an admin turns it on. The rule's days before an account plan's next QBR, it tells the QBR
/// owner in the app (all Leads when there is none) that the QBR pack is ready, and leaves a note in the account's Sync activity
/// log, both pointing at the account plan, where the pack downloads as a PDF (QbrPackController) made fresh for whoever
/// opens it, so nobody sees money they couldn't see anyway. Once per due date; QBRs already overdue are left to the reminders
/// rule. Nothing is emailed: there is no mail sending yet (issue #532).
/// </summary>
public static class QbrPacks
{
    public const string JobKey = "account_plans.qbr_pack";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Unreadable or out of range (1 to 60 days) means the default 14.</summary>
    public static QbrPackSettings Parse(string? json)
    {
        try
        {
            var s = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<QbrPackSettings>(json, Json);
            return s is { DaysBefore: >= 1 and <= 60 } ? s : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public static async Task<(object Summary, bool PublishedNotification)> RunAsync(string conditionsJson, PlatformDbContext db, IMessageBus bus, DateOnly today, CancellationToken ct)
    {
        var days = Parse(conditionsJson).DaysBefore;
        var due = (await AccountPlans.QbrsDueByAsync(db, today.AddDays(days), today, null, ct)).Where(d => d.DueDate >= today).ToList();
        var ids = due.Select(d => d.AccountId).ToList();
        var plans = await db.AccountPlans.Where(p => ids.Contains(p.AccountId)).ToDictionaryAsync(p => p.AccountId, ct);
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).Select(u => u.Id).ToListAsync(ct);

        var sent = 0;
        foreach (var d in due)
        {
            var plan = plans[d.AccountId];
            if (plan.QbrPackSentDue == d.DueDate) continue;
            plan.QbrPackSentDue = d.DueDate;
            var now = DateTimeOffset.UtcNow;
            var link = $"/accounts/{d.AccountId}?tab=plan";
            db.AccountActivities.Add(new SamAccountActivity
            {
                Id = Guid.NewGuid(),
                AccountId = d.AccountId,
                // Not "QBR": a pack being ready is not the QBR, and must not move the next one along
                ActivityType = "Other",
                ActivityDate = today,
                Summary = $"QBR pack ready for the QBR due {d.DueDate:d MMM yyyy}. Download it from the Plan tab.",
                CreatedAt = now,
                UpdatedAt = now,
            });
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                SourceApp = "samsync",
                Action = "QbrPackReady",
                EntitySchema = "samsync",
                EntityTable = "account_plans",
                EntityId = d.AccountId,
                DiffJson = JsonSerializer.Serialize(new { actorEmail = "system@samsync", data = new { dueDate = d.DueDate, ownerUserId = d.OwnerUserId } }, Json),
                OccurredAt = now,
            });
            // Issue #28: publishing saves, so the notification, the activity and the note that it was sent are written together
            await bus.PublishAsync("samsync", "samsync.account_plan.qbr_pack_ready", new
            {
                recipientUserId = d.OwnerUserId is Guid o && users.Contains(o) ? o : (Guid?)null,
                recipientRoles = new[] { "Lead" },
                channels = new[] { "in_app" },
                accountId = d.AccountId,
                title = $"QBR pack ready: {d.AccountName}",
                message = $"The QBR for {d.AccountName} is due on {d.DueDate:d MMM yyyy}. Its pack is ready to download from the account plan.",
                deepLinkUrl = link,
            }, ct: ct);
            sent++;
        }
        return (new { days, due = due.Count, sent }, sent > 0);
    }
}
