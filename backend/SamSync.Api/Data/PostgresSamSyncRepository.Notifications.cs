using SamSyncOrbit.SharedData;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// In-app notifications, per-user notification preferences and admin broadcasts.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(
        Guid? recipientUserId,
        bool unreadOnly = false,
        CancellationToken ct = default)
    {
        // Only ever one person's: no signed-in person means nobody's, never everybody's
        if (!recipientUserId.HasValue) return [];
        var query = db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == recipientUserId.Value);
        if (unreadOnly)
        {
            query = query.Where(n => !n.IsRead);
        }

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .Select(n => new NotificationDto
            {
                Id = n.Id.ToString(),
                SourceApp = n.SourceApp,
                EventType = n.EventType,
                Title = n.Title,
                Message = n.Message,
                DeepLinkUrl = n.DeepLinkUrl,
                IsRead = n.IsRead,
                ReadAt = n.ReadAt.HasValue ? n.ReadAt.Value.ToString("O") : null,
                CreatedAt = n.CreatedAt.ToString("O")
            })
            .ToListAsync(ct);
    }

    public async Task<NotificationSummaryDto> GetNotificationSummaryAsync(
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        if (!recipientUserId.HasValue) return new NotificationSummaryDto(0, 0);
        var query = db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == recipientUserId.Value);

        var total = await query.CountAsync(ct);
        var unread = await query.CountAsync(n => !n.IsRead, ct);
        return new NotificationSummaryDto(unread, total);
    }

    public async Task<(int Unread, string? LatestId)> GetNotificationStateAsync(Guid? recipientUserId, CancellationToken ct = default)
    {
        if (!recipientUserId.HasValue) return (0, null);
        var mine = db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == recipientUserId.Value);
        var latest = await mine
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new { n.Id, Unread = mine.Count(x => !x.IsRead) })
            .FirstOrDefaultAsync(ct);
        return (latest?.Unread ?? 0, latest?.Id.ToString());
    }

    public async Task<bool> MarkNotificationReadAsync(
        string id,
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var nid) || !recipientUserId.HasValue) return false;

        var item = await db.Notifications.FirstOrDefaultAsync(n => n.Id == nid && n.RecipientUserId == recipientUserId.Value, ct);
        if (item is null) return false;

        if (!item.IsRead)
        {
            item.IsRead = true;
            item.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    public async Task<int> MarkAllNotificationsReadAsync(
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        if (!recipientUserId.HasValue) return 0;

        var unread = await db.Notifications
            .Where(n => n.RecipientUserId == recipientUserId.Value && !n.IsRead)
            .ToListAsync(ct);

        if (unread.Count == 0) return 0;

        var now = DateTimeOffset.UtcNow;
        foreach (var item in unread)
        {
            item.IsRead = true;
            item.ReadAt = now;
        }

        await db.SaveChangesAsync(ct);
        return unread.Count;
    }

    public async Task<NotificationPreferencesDto> GetNotificationPreferencesAsync(
        Guid? userId,
        CancellationToken ct = default)
    {
        if (!userId.HasValue)
        {
            return new NotificationPreferencesDto();
        }

        var pref = await db.UserPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId.Value, ct);
        if (pref is null)
        {
            return new NotificationPreferencesDto();
        }

        var (inApp, email, teams) = ParseChannelPreferences(pref.ChannelsJson);
        return new NotificationPreferencesDto(inApp, email, teams, pref.IsMorningSummaryEnabled,
            NotificationTypes.ParseMuted(pref.MutedNotificationTypes));
    }

    public async Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(
        Guid? userId,
        NotificationPreferencesDto preferences,
        CancellationToken ct = default)
    {
        if (!userId.HasValue)
        {
            return preferences;
        }

        var pref = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == userId.Value, ct);
        var channelsJson = JsonSerializer.Serialize(new
        {
            inApp = preferences.InApp,
            email = preferences.Email,
            teams = preferences.Teams
        }, JsonOptions);

        if (pref is null)
        {
            pref = new SharedUserPreference
            {
                UserId = userId.Value,
                IsMorningSummaryEnabled = preferences.MorningSummaryEnabled,
                ChannelsJson = channelsJson,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            db.UserPreferences.Add(pref);
        }
        else
        {
            pref.IsMorningSummaryEnabled = preferences.MorningSummaryEnabled;
            pref.ChannelsJson = channelsJson;
            pref.UpdatedAt = DateTimeOffset.UtcNow;
        }

        if (preferences.MutedTypes is not null)
        {
            pref.MutedNotificationTypes = JsonSerializer.Serialize(preferences.MutedTypes);
        }

        await db.SaveChangesAsync(ct);
        return preferences with { MutedTypes = NotificationTypes.ParseMuted(pref.MutedNotificationTypes) };
    }

    public async Task<int> DispatchDirectNotificationsAsync(
        AdminNotificationDispatch dispatch,
        CancellationToken ct = default)
    {
        var activeUsers = db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null);
        var roles = dispatch.RecipientRoles?.Select(r => r?.ToLowerInvariant()).ToList();

        IQueryable<SharedUser>? targets = dispatch.Audience.ToLowerInvariant() switch
        {
            "all" => activeUsers,
            "users" when dispatch.RecipientUserIds is { Count: > 0 } =>
                activeUsers.Where(u => dispatch.RecipientUserIds.Contains(u.Id)),
            "roles" when roles is { Count: > 0 } =>
                activeUsers.Where(u => roles.Contains(u.AppRole.ToLower())),
            _ => null
        };
        if (targets is null) return 0;

        var recipients = await targets.Select(u => u.Id).Distinct().ToListAsync(ct);
        if (recipients.Count == 0)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        var batchId = Guid.NewGuid().ToString("N");
        var eventType = string.Equals(dispatch.Audience, "all", StringComparison.OrdinalIgnoreCase)
            ? "samsync.admin.announcement"
            : "samsync.admin.direct";
        var muted = (await db.UserPreferences.AsNoTracking().Where(p => recipients.Contains(p.UserId)).ToListAsync(ct))
            .Where(p => NotificationTypes.IsMuted(p.MutedNotificationTypes, eventType))
            .Select(p => p.UserId)
            .ToHashSet();
        recipients.RemoveAll(muted.Contains);
        var logsJson = JsonSerializer.Serialize(new[]
        {
            new { channel = "in_app", status = "Delivered", at = now, sentBy = dispatch.SentByEmail }
        }, JsonOptions);

        foreach (var recipient in recipients)
        {
            db.Notifications.Add(new PlatformNotification
            {
                Id = Guid.NewGuid(),
                RecipientUserId = recipient,
                SourceApp = "samsync",
                EventType = eventType,
                DedupeKey = $"admin-{batchId}-{recipient:N}",
                Title = dispatch.Title,
                Message = dispatch.Message,
                DeepLinkUrl = dispatch.DeepLinkUrl,
                IsRead = false,
                DeliveryLogsJson = logsJson,
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        return recipients.Count;
    }

    private static (bool InApp, bool Email, bool Teams) ParseChannelPreferences(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (true, false, false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (true, false, false);

            var inApp = doc.RootElement.TryGetProperty("inApp", out var ia) && ia.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? ia.GetBoolean()
                : true;
            var email = doc.RootElement.TryGetProperty("email", out var em) && em.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? em.GetBoolean()
                : false;
            var teams = doc.RootElement.TryGetProperty("teams", out var tm) && tm.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? tm.GetBoolean()
                : false;

            return (inApp, email, teams);
        }
        catch
        {
            return (true, false, false);
        }
    }
}
