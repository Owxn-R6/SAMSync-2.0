using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Notifications;

public sealed class OutboxNotificationWorker(
    IServiceScopeFactory scopeFactory,
    IEnumerable<INotificationChannel> channels,
    NotificationBroadcaster broadcaster,
    ILogger<OutboxNotificationWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IReadOnlyList<INotificationChannel> _channels = channels.ToList();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private readonly SemaphoreSlim _processingLock = new(1, 1);

    public void TriggerImmediatePoll()
    {
        if (_wakeSignal.CurrentCount == 0)
        {
            _wakeSignal.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error processing notification outbox events.");
            }

            try
            {
                await _wakeSignal.WaitAsync(TimeSpan.FromSeconds(10), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Attempts an event gets before it is dead-lettered (issue #28).</summary>
    public const int MaxAttempts = 5;

    /// <summary>Key in the event's payload where the worker keeps which channel reached whom, between attempts.</summary>
    public const string DeliveryStateKey = "_delivery";

    /// <summary>Wait before attempt n+1: 30s, 2m, 8m, 32m (capped at an hour).</summary>
    /// <summary>
    /// platform.notifications only takes samsync, orbit or platform (ck_notifications_source_app), and all of a batch
    /// is saved at once, so one event from automation, admin or notification would stop every event in it.
    /// </summary>
    public static string NotificationSourceApp(string? source) =>
        source is "samsync" or "orbit" ? source : "platform";

    public static TimeSpan BackoffAfter(int failedAttempts) =>
        TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(4, Math.Max(0, failedAttempts - 1))));

    public async Task<int> ProcessPendingBatchAsync(CancellationToken ct)
    {
        await _processingLock.WaitAsync(ct);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var startedAt = DateTimeOffset.UtcNow;

            // Events waiting out a back-off stay Pending, so read a few more than we'll handle and skip those
            var pending = (await db.OutboxEvents
                    .Where(e => e.Status == "Pending")
                    .OrderBy(e => e.CreatedAt)
                    .Take(100)
                    .ToListAsync(ct))
                .Where(e => NextAttemptAt(e) is not { } next || next <= startedAt)
                .Take(25)
                .ToList();

            if (pending.Count == 0)
            {
                return 0;
            }

            var activeUsers = await db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.ArchivedAt == null)
                .ToListAsync(ct);

            var usersById = activeUsers.ToDictionary(u => u.Id);
            var userPrefsById = await db.UserPreferences.AsNoTracking()
                .ToDictionaryAsync(p => p.UserId, ct);

            var processedCount = 0;

            foreach (var evt in pending)
            {
                try
                {
                    var payload = JsonNode.Parse(evt.PayloadJson) as JsonObject ?? new JsonObject();
                    var state = payload[DeliveryStateKey] as JsonObject ?? new JsonObject();
                    var reached = state["recipients"] as JsonObject ?? new JsonObject();
                    payload.Remove(DeliveryStateKey);

                    using var doc = JsonDocument.Parse(payload.ToJsonString());
                    var root = doc.RootElement;

                    var title = ReadString(root, "title") ?? evt.EventType;
                    var message = ReadString(root, "message") ?? payload.ToJsonString();
                    var deepLinkUrl = ReadString(root, "deepLinkUrl");
                    var explicitChannels = ReadStringSet(root, "channels");

                    var recipients = ResolveRecipients(root, activeUsers, usersById);
                    var stillFailing = new List<string>();
                    var gaveUp = new List<string>();
                    var lastAttempt = evt.RetryCount + 1 >= MaxAttempts;

                    foreach (var recipient in recipients)
                    {
                        var dedupeKey = $"outbox-{evt.Id:N}-{recipient.Id:N}";
                        var recipientKey = recipient.Id.ToString("N");
                        var done = reached[recipientKey] as JsonObject;
                        var existing = await db.Notifications.FirstOrDefaultAsync(n => n.DedupeKey == dedupeKey, ct);

                        // A recipient handled before this delivery state existed, or fully handled earlier
                        if (existing is not null && done is null)
                        {
                            continue;
                        }

                        done ??= new JsonObject();

                        userPrefsById.TryGetValue(recipient.Id, out var prefRow);
                        var prefs = NotificationChannelPreferences.Parse(prefRow?.ChannelsJson);

                        var inAppExplicit = explicitChannels is not null && explicitChannels.Contains("in_app");
                        var storeInApp = prefs.InApp || inAppExplicit;

                        var now = DateTimeOffset.UtcNow;
                        var notification = existing ?? new PlatformNotification
                        {
                            Id = Guid.NewGuid(),
                            RecipientUserId = recipient.Id,
                            SourceApp = NotificationSourceApp(evt.SourceApp),
                            EventType = evt.EventType,
                            DedupeKey = dedupeKey,
                            Title = title,
                            Message = message,
                            DeepLinkUrl = deepLinkUrl,
                            IsRead = false,
                            CreatedAt = now
                        };

                        var logs = existing is null
                            ? new List<ChannelDeliveryLog>
                            {
                                new("in_app", storeInApp ? "Delivered" : "Muted", now, storeInApp ? null : "Disabled in user preferences")
                            }
                            : ReadLogs(existing.DeliveryLogsJson);

                        var dispatchCtx = new NotificationDispatchContext(notification, recipient, prefs, explicitChannels);
                        foreach (var channel in _channels)
                        {
                            if (!channel.IsConfigured && !(explicitChannels is not null && explicitChannels.Contains(channel.ChannelName)))
                            {
                                continue;
                            }

                            // Only channels that haven't reached this person yet, so a retry never sends twice
                            if (done[channel.ChannelName] is JsonValue prior && prior.GetValue<string>() != "Retrying")
                            {
                                continue;
                            }

                            var log = await channel.SendAsync(dispatchCtx, ct);
                            if (log.Status == "Failed" && log.Retryable)
                            {
                                if (lastAttempt)
                                {
                                    log = log with { Detail = $"{log.Detail} (gave up after {MaxAttempts} attempts)", Retryable = false };
                                    gaveUp.Add($"{channel.ChannelName} to {recipient.Email}: {log.Detail}");
                                }
                                else
                                {
                                    log = log with { Status = "Retrying" };
                                }
                            }

                            if (log.Status == "Retrying")
                            {
                                stillFailing.Add($"{channel.ChannelName} to {recipient.Email}: {log.Detail}");
                            }

                            done[channel.ChannelName] = log.Status;
                            logs.RemoveAll(l => l.Channel == channel.ChannelName);
                            logs.Add(log);
                        }

                        reached[recipientKey] = done;

                        if (existing is not null)
                        {
                            existing.DeliveryLogsJson = JsonSerializer.Serialize(logs, JsonOptions);
                        }
                        else if (storeInApp)
                        {
                            notification.DeliveryLogsJson = JsonSerializer.Serialize(logs, JsonOptions);
                            db.Notifications.Add(notification);
                            broadcaster.NotifyUser(recipient.Id);
                        }
                    }

                    if (gaveUp.Count > 0)
                    {
                        // Issue #28: out of attempts. Kept as DeadLetter so the admin console's count shows it
                        evt.RetryCount++;
                        evt.Status = "DeadLetter";
                        evt.LastError = Truncate(string.Join("; ", gaveUp), 2000);
                        evt.ProcessedAt = DateTimeOffset.UtcNow;
                        logger.LogError("Outbox event {EventId} dead-lettered after {RetryCount} attempts: {Error}", evt.Id, evt.RetryCount, evt.LastError);
                    }
                    else if (stillFailing.Count == 0)
                    {
                        evt.Status = "Processed";
                        evt.LastError = null;
                        evt.ProcessedAt = DateTimeOffset.UtcNow;
                        processedCount++;
                    }
                    else
                    {
                        // Issue #28: a channel that may work later keeps the event Pending, with back-off
                        evt.RetryCount++;
                        evt.LastError = Truncate(string.Join("; ", stillFailing), 2000);
                        state["nextAttemptAt"] = DateTimeOffset.UtcNow.Add(BackoffAfter(evt.RetryCount)).ToString("O");
                        logger.LogWarning("Outbox event {EventId} will be retried (attempt {RetryCount}): {Error}", evt.Id, evt.RetryCount, evt.LastError);
                    }

                    state["recipients"] = reached;
                    payload[DeliveryStateKey] = state;
                    evt.PayloadJson = payload.ToJsonString();
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    evt.RetryCount++;
                    evt.LastError = ex.Message;
                    evt.Status = evt.RetryCount >= MaxAttempts ? "DeadLetter" : "Pending";
                    logger.LogWarning(ex, "Failed to process outbox event {EventId} (attempt {RetryCount})", evt.Id, evt.RetryCount);
                }
            }

            await db.SaveChangesAsync(ct);
            return processedCount;
        }
        finally
        {
            _processingLock.Release();
        }
    }

    /// <summary>When a Pending event that failed before may be tried again, or null to try it now.</summary>
    public static DateTimeOffset? NextAttemptAt(PlatformOutboxEvent evt)
    {
        if (evt.RetryCount == 0 || !evt.PayloadJson.Contains(DeliveryStateKey, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var raw = (JsonNode.Parse(evt.PayloadJson) as JsonObject)?[DeliveryStateKey]?["nextAttemptAt"]?.GetValue<string>();
            return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static List<ChannelDeliveryLog> ReadLogs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<ChannelDeliveryLog>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static List<SharedUser> ResolveRecipients(
        JsonElement root,
        IReadOnlyList<SharedUser> activeUsers,
        IReadOnlyDictionary<Guid, SharedUser> usersById)
    {
        var resolved = new List<SharedUser>();
        var seen = new HashSet<Guid>();

        if (TryGetPropertyCaseInsensitive(root, "broadcastAll", out var broadcastEl) &&
            broadcastEl.ValueKind == JsonValueKind.True)
        {
            foreach (var user in activeUsers)
            {
                if (seen.Add(user.Id))
                {
                    resolved.Add(user);
                }
            }

            return resolved;
        }

        if (TryGetPropertyCaseInsensitive(root, "recipientUserId", out var singleEl) &&
            singleEl.ValueKind == JsonValueKind.String &&
            Guid.TryParse(singleEl.GetString(), out var singleId) &&
            usersById.TryGetValue(singleId, out var singleUser) &&
            seen.Add(singleUser.Id))
        {
            resolved.Add(singleUser);
        }

        if (TryGetPropertyCaseInsensitive(root, "recipientUserIds", out var multiEl) &&
            multiEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in multiEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(item.GetString(), out var id) &&
                    usersById.TryGetValue(id, out var user) &&
                    seen.Add(user.Id))
                {
                    resolved.Add(user);
                }
            }
        }

        if (resolved.Count == 0 &&
            TryGetPropertyCaseInsensitive(root, "recipientRoles", out var rolesEl) &&
            rolesEl.ValueKind == JsonValueKind.Array)
        {
            var targetRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in rolesEl.EnumerateArray())
            {
                var role = item.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(role))
                {
                    targetRoles.Add(role);
                }
            }

            if (targetRoles.Count > 0)
            {
                foreach (var user in activeUsers)
                {
                    if (targetRoles.Contains(user.AppRole) && seen.Add(user.Id))
                    {
                        resolved.Add(user);
                    }
                }
            }
        }

        if (resolved.Count == 0)
        {
            foreach (var user in activeUsers)
            {
                if ((string.Equals(user.AppRole, "Admin", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(user.AppRole, "Lead", StringComparison.OrdinalIgnoreCase)) &&
                    seen.Add(user.Id))
                {
                    resolved.Add(user);
                }
            }
        }

        return resolved;
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static HashSet<string>? ReadStringSet(JsonElement root, string name)
    {
        if (!TryGetPropertyCaseInsensitive(root, name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in prop.EnumerateArray())
        {
            var val = item.GetString()?.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(val))
            {
                set.Add(val);
            }
        }

        return set.Count > 0 ? set : null;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement root, string name, out JsonElement value)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in root.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
