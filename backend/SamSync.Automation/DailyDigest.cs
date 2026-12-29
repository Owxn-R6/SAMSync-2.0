using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSync.Automation;

/// <summary>
/// Issue #665: per person, the non-urgent notifications still unread since yesterday's 07:00 (London), and their tasks and
/// follow-ups due today. ORBIT raises no notifications of its own yet, so there are none of ORBIT's to list.
/// </summary>
public static class DailyDigest
{
    private const int LineLength = 200;

    public static async Task<IReadOnlyList<OwnerDigest>> BuildAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var today = LondonClock.Date(now);
        var since = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(today.AddDays(-1).ToDateTime(new TimeOnly(7, 0)), LondonClock.Zone), TimeSpan.Zero);

        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var prefs = await db.UserPreferences.AsNoTracking().ToDictionaryAsync(p => p.UserId, ct);

        var found = new Dictionary<Guid, Dictionary<string, List<DigestLine>>>();
        void Add(Guid? userId, string section, string text, string link)
        {
            if (userId is not { } id || !users.ContainsKey(id) || prefs.GetValueOrDefault(id)?.IsMorningSummaryEnabled == false) return;
            if (!found.TryGetValue(id, out var sections)) found[id] = sections = [];
            if (!sections.TryGetValue(section, out var lines)) sections[section] = lines = [];
            lines.Add(new(text.Length <= LineLength ? text : text[..LineLength] + "...", link));
        }

        var unread = await db.Notifications.AsNoTracking()
            .Where(n => !n.IsRead && n.CreatedAt >= since && n.EventType != "samsync.digest.weekly")
            .OrderBy(n => n.CreatedAt)
            .ToListAsync(ct);
        foreach (var n in unread)
        {
            if (NotificationTypes.IsUrgent(n.EventType)
                || NotificationTypes.IsMuted(prefs.GetValueOrDefault(n.RecipientUserId)?.MutedNotificationTypes, n.EventType)) continue;
            Add(n.RecipientUserId, "Unread notifications", $"{n.Title}: {n.Message}",
                n.DeepLinkUrl is { } link && link.StartsWith('/') && !link.StartsWith("//", StringComparison.Ordinal) ? link : "/");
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
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        foreach (var a in followUps.Where(a => accounts.ContainsKey(a.AccountId)))
            Add(WeeklyDigest.FollowUpOwnerOf(a, users), "Due today",
                $"{accounts[a.AccountId]}: {a.ActivityType} follow-up", $"/accounts/{a.AccountId}");

        return found.Select(u => new OwnerDigest(u.Key, u.Value.Select(s => new DigestSection(s.Key, s.Value)).ToList())).ToList();
    }
}
