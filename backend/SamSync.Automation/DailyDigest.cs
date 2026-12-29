using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>
/// Issue #665: per person, the notifications whose email was held for the digest (#703), and what "My work"
/// (frontend/src/data/myWork.ts) has for them today: tasks, follow-ups, renewal follow-ups and meetings. ORBIT raises no notifications of its own yet, so there are none of ORBIT's to list.
/// </summary>
public static class DailyDigest
{
    private const int LineLength = 200;

    /// <summary>Nothing on a Saturday or Sunday (London): held items wait for Monday.</summary>
    /// <param name="dealtWith">Filled with the held notifications this digest settles, tracked, for the sender to unmark.</param>
    public static async Task<IReadOnlyList<OwnerDigest>> BuildAsync(
        SamSyncDbContext db, DateTimeOffset now, CancellationToken ct, List<PlatformNotification>? dealtWith = null)
    {
        var today = LondonClock.Date(now);
        if (today.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return [];

        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var prefs = await db.UserPreferences.AsNoTracking().ToDictionaryAsync(p => p.UserId, ct);

        var found = new Dictionary<Guid, Dictionary<string, List<DigestLine>>>();
        bool Add(Guid? userId, string section, string text, string link)
        {
            if (userId is not { } id || !users.ContainsKey(id) || prefs.GetValueOrDefault(id)?.IsMorningSummaryEnabled == false) return false;
            if (!found.TryGetValue(id, out var sections)) found[id] = sections = [];
            if (!sections.TryGetValue(section, out var lines)) sections[section] = lines = [];
            lines.Add(new(text.Length <= LineLength ? text : text[..LineLength] + "...", link));
            return true;
        }

        // Everything held, however old or already read: its email has not gone
        var held = await db.Notifications
            .Where(n => n.DigestPending)
            .OrderBy(n => n.CreatedAt)
            .ToListAsync(ct);
        foreach (var n in held)
        {
            // Switched off since it was held: dropped, not saved up
            if (NotificationTypes.IsMuted(prefs.GetValueOrDefault(n.RecipientUserId)?.MutedNotificationTypes, n.EventType)
                || Add(n.RecipientUserId, "Notifications", $"{n.Title}: {n.Message}",
                    n.DeepLinkUrl is { } link && link.StartsWith('/') && !link.StartsWith("//", StringComparison.Ordinal) ? link : "/"))
                dealtWith?.Add(n);
        }

        var tasks = await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.StatusCode != "Completed" && t.BookedAt != null)
            .ToListAsync(ct);
        // Booked dates are saved as midnight UTC, so the UTC date is the day that was picked
        foreach (var t in tasks.Where(t => DateOnly.FromDateTime(t.BookedAt!.Value.UtcDateTime) == today))
            Add(t.AssignedUserId, "Due today", $"Task: {t.TaskName}", "/tasks");

        var followUps = await db.AccountActivities.AsNoTracking()
            .Where(a => a.ArchivedAt == null && !a.FollowUpDone && a.FollowUpDate == today)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .ToDictionaryAsync(a => a.Id, ct);
        foreach (var a in followUps.Where(a => accounts.ContainsKey(a.AccountId)))
            Add(WeeklyDigest.FollowUpOwnerOf(a, users), "Due today",
                $"{accounts[a.AccountId].Name}: {a.ActivityType} follow-up", $"/accounts/{a.AccountId}");

        // "My customers", as My work counts them: any of the named roles on the account.
        // shortcut: a role held only as a list name with no Sync user is missed (account manager aside, matched by name)
        var profiles = (await db.AccountProfiles.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct))
            .ToDictionary(p => p.AccountId);
        IEnumerable<Guid> PeopleOn(Guid accountId)
        {
            var p = profiles.GetValueOrDefault(accountId);
            var manager = accounts[accountId].AccountManager?.Trim();
            return new[] { p?.SamSupportUserId, p?.IntelAnalystUserId, p?.L3EscalationUserId, p?.ItxmSpecialistUserId }
                .OfType<Guid>()
                .Concat(users.Where(u => string.Equals(u.Value, manager, StringComparison.OrdinalIgnoreCase)).Select(u => u.Key))
                .Distinct();
        }

        var renewals = await db.AccountRenewals.AsNoTracking()
            .Where(r => r.ArchivedAt == null && r.NextActionDue == today && r.Outcome != "Renewed" && r.Outcome != "Lost")
            .ToListAsync(ct);
        foreach (var r in renewals.Where(r => accounts.ContainsKey(r.AccountId)))
            foreach (var id in PeopleOn(r.AccountId))
                Add(id, "Due today", $"{accounts[r.AccountId].Name}: renewal follow-up: {r.NextAction ?? "Follow up"}",
                    $"/accounts/{r.AccountId}?tab=renewals");

        var meetings = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.ArchivedAt == null && e.ScheduledDate == today && e.Status != "Cancelled" && e.Status != "Completed")
            .OrderBy(e => e.StartsAt)
            .ToListAsync(ct);
        foreach (var e in meetings.Where(e => accounts.ContainsKey(e.AccountId)))
        {
            var invited = users.Where(u => u.Key == e.OrganiserUserId
                || e.Attendees.Split([',', ';', '\n'], StringSplitOptions.TrimEntries).Contains(u.Value, StringComparer.OrdinalIgnoreCase)).Select(u => u.Key);
            var at = e.StartsAt is { } start ? $" at {TimeZoneInfo.ConvertTime(start, LondonClock.Zone):HH:mm}" : "";
            foreach (var id in invited.Union(PeopleOn(e.AccountId)))
                Add(id, "Due today", $"{accounts[e.AccountId].Name}: {e.Title}{at}", "/calendar");
        }

        return found.Select(u => new OwnerDigest(u.Key, u.Value.Select(s => new DigestSection(s.Key, s.Value)).ToList())).ToList();
    }
}
