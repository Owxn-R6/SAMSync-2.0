using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>The "Renewal Decision Due" rule's conditions: remind when a customer's decide-by day is this many months away or less.</summary>
public sealed record RenewalDecisionSettings(int Months = 6);

/// <summary>
/// Issue #549: a built-in rule, off until an admin turns it on, that reminds a renewal's owner (all Leads when it has none) once
/// its customer must decide within the rule's months. The decide-by day is NoticeDays' (the same as ORBIT and the renewals page),
/// or the end date when nobody has said how much notice the service needs. Once per decide-by day; answered, renewed or lost ones are skipped.
/// </summary>
public static class RenewalDecisions
{
    public const string JobKey = "renewals.decision_due";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Unreadable or out of range (1 to 24 months) means the default 6.</summary>
    public static RenewalDecisionSettings Parse(string? json)
    {
        try
        {
            var s = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<RenewalDecisionSettings>(json, Json);
            return s is { Months: >= 1 and <= 24 } ? s : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public static async Task<(object Summary, bool PublishedNotification)> RunAsync(string conditionsJson, PlatformDbContext db, IMessageBus bus, DateOnly today, CancellationToken ct)
    {
        var months = Parse(conditionsJson).Months;
        var renewals = await (from r in db.AccountRenewals
                              join a in db.Accounts on r.AccountId equals a.Id
                              where r.ArchivedAt == null && !r.IsExpired && r.EndDate >= today && r.Answer == null
                                  && r.Outcome != "Renewed" && r.Outcome != "Lost" && a.ArchivedAt == null && a.RetiredAt == null
                              select new { Renewal = r, a.Name }).ToListAsync(ct);
        var serviceIds = renewals.Select(x => x.Renewal.ServiceId).OfType<Guid>().Distinct().ToList();
        var services = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).Select(u => u.Id).ToListAsync(ct);

        var due = 0;
        var sent = 0;
        foreach (var x in renewals)
        {
            var r = x.Renewal;
            var decide = r.ServiceId is Guid sid && services.TryGetValue(sid, out var s)
                && NoticeDays.LastDay(r.EndDate.ToDateTime(TimeOnly.MinValue), s.NoticeAmount, s.NoticeUnit) is DateTime d
                ? DateOnly.FromDateTime(d) : r.EndDate;
            if (decide > today.AddMonths(months)) continue;
            due++;
            if (r.DecisionRemindedFor == decide) continue;
            r.DecisionRemindedFor = decide;
            // Issue #28: publishing saves, so the reminder and the note that it was sent are written together
            await bus.PublishAsync("samsync", "samsync.renewal.decision_due", new
            {
                recipientUserId = r.OwnerUserId is Guid o && users.Contains(o) ? o : (Guid?)null,
                recipientRoles = new[] { "Lead" },
                channels = new[] { "in_app" },
                accountId = r.AccountId,
                renewalId = r.Id,
                title = decide < today ? $"Renewal decision overdue: {x.Name}" : $"Renewal decision due: {x.Name}",
                message = $"{x.Name} must decide about the renewal ending {r.EndDate:d MMM yyyy} by {decide:d MMM yyyy}, and hasn't answered yet.",
                deepLinkUrl = $"/accounts/{r.AccountId}?tab=renewals",
            }, ct: ct);
            sent++;
        }
        return (new { months, due, sent }, sent > 0);
    }
}
