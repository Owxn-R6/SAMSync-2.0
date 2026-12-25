using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>
/// Issue #555: a built-in rule, off until an admin turns it on, that reminds in the app when a vendor audit's key date has
/// passed and isn't done: the account's SAM Support owner, else all Leads. Once per due date; closed or deleted audits and
/// retired customers are skipped.
/// </summary>
public static class VendorAuditReminders
{
    public const string JobKey = "vendor_audits.milestone_overdue";

    public static async Task<(object Summary, bool PublishedNotification)> RunAsync(PlatformDbContext db, IMessageBus bus, DateOnly today, CancellationToken ct)
    {
        var overdue = await (from m in db.VendorAuditMilestones
                             join v in db.VendorAudits on m.AuditId equals v.Id
                             join a in db.Accounts on v.AccountId equals a.Id
                             where m.DoneOn == null && m.DueDate < today && v.ArchivedAt == null && v.Status != "Closed"
                                 && a.ArchivedAt == null && a.RetiredAt == null
                             select new { Milestone = m, v.AccountId, v.Publisher, a.Name }).ToListAsync(ct);
        var accountIds = overdue.Select(x => x.AccountId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var samSupport = (await db.AccountProfiles.AsNoTracking().Where(p => accountIds.Contains(p.AccountId) && p.ArchivedAt == null).ToListAsync(ct))
            .Select(p => (p.AccountId, Owner: Escalations.OwnerOf(p, lookups, users).Id))
            .Where(x => x.Owner is Guid id && users.ContainsKey(id))
            .ToDictionary(x => x.AccountId, x => x.Owner!.Value);

        var sent = 0;
        foreach (var x in overdue)
        {
            var m = x.Milestone;
            if (m.RemindedFor == m.DueDate) continue;
            m.RemindedFor = m.DueDate;
            // Issue #28: publishing saves, so the reminder and the note that it was sent are written together
            await bus.PublishAsync("samsync", "samsync.vendor_audit.milestone_overdue", new
            {
                recipientUserId = samSupport.TryGetValue(x.AccountId, out var s) ? s : (Guid?)null,
                recipientRoles = new[] { "Lead" },
                channels = new[] { "in_app" },
                accountId = x.AccountId,
                auditId = m.AuditId,
                title = $"Vendor audit date overdue: {x.Name}",
                message = $"\"{m.Title}\" in the {x.Publisher} audit of {x.Name} was due on {m.DueDate:d MMM yyyy} and isn't marked done.",
                deepLinkUrl = $"/accounts/{x.AccountId}?tab=plan",
            }, ct: ct);
            sent++;
        }
        return (new { overdue = overdue.Count, sent }, sent > 0);
    }
}
