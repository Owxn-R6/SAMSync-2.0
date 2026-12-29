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
    ILogger<OutboxNotificationWorker> logger,
    IJobLock jobLock) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IReadOnlyList<INotificationChannel> _channels = channels.ToList();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);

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
                await ProcessPendingBatchAsync(stoppingToken, waitForTurn: false);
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

    /// <summary>Kept on an event that named nobody who is still active (issue #492).</summary>
    public const string NoRecipientReason = "Skipped: no active recipient could be resolved, so nothing was sent.";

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

    /// <summary>One dispatcher at a time across replicas, so no message is sent twice. A request waits its turn;
    /// the background loop passes <paramref name="waitForTurn"/> false and leaves the work to whoever has it.</summary>
    public async Task<int> ProcessPendingBatchAsync(CancellationToken ct, bool waitForTurn = true)
    {
        await using var turn = await jobLock.AcquireAsync("notifications:outbox", waitForTurn, ct);
        if (turn is null)
        {
            return 0;
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var startedAt = DateTimeOffset.UtcNow;

        // Events waiting out a back-off stay Pending, so leave them out before taking a batch.
        // A requeued event (RetryCount 0) goes at once, whatever its last back-off was.
        var pending = await db.OutboxEvents
            .Where(e => e.Status == "Pending" && (e.RetryCount == 0 || e.NextAttemptAt == null || e.NextAttemptAt <= startedAt))
            .OrderBy(e => e.CreatedAt)
            .Take(25)
            .ToListAsync(ct);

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

        // Issue #665: emails are only held for the daily digest while that rule is switched on
        var digestOn = await db.AutomationRules.AsNoTracking()
            .AnyAsync(r => r.JobKey == NotificationTypes.DailyDigestJob && r.IsEnabled, ct);

        var processedCount = 0;

        foreach (var evt in pending)
        {
            JsonObject? payload = null;
            var state = new JsonObject();
            var reached = new JsonObject();
            var failures = new JsonObject();
            try
            {
                payload = JsonNode.Parse(evt.PayloadJson) as JsonObject ?? new JsonObject();
                state = payload[DeliveryStateKey] as JsonObject ?? state;
                reached = state["recipients"] as JsonObject ?? reached;
                failures = state["failures"] as JsonObject ?? failures;
                payload.Remove(DeliveryStateKey);

                using var doc = JsonDocument.Parse(payload.ToJsonString());
                var root = doc.RootElement;

                var title = ReadString(root, "title") ?? evt.EventType;
                var message = ReadString(root, "message") ?? payload.ToJsonString();
                var deepLinkUrl = ReadString(root, "deepLinkUrl");
                var explicitChannels = ReadStringSet(root, "channels");
                // Set by writers whose text comes from someone signed out (an access request), so it never leaves the app
                var inAppOnly = TryGetPropertyCaseInsensitive(root, "inAppOnly", out var inAppOnlyEl) && inAppOnlyEl.ValueKind == JsonValueKind.True;

                // Issue #665: the digest itself is an email and nothing else: no bell entry, no webhook
                var emailOnly = TryGetPropertyCaseInsensitive(root, "emailOnly", out var emailOnlyEl) && emailOnlyEl.ValueKind == JsonValueKind.True;
                var urgent = NotificationTypes.IsUrgent(evt.EventType);

                var recipients = ResolveRecipients(root, activeUsers, usersById);
                var stillFailing = new List<string>();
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

                    // Recorded before anything is sent, so an error part-way through still leaves what went
                    done ??= new JsonObject();
                    reached[recipientKey] = done;

                    userPrefsById.TryGetValue(recipient.Id, out var prefRow);
                    var prefs = NotificationChannelPreferences.Parse(prefRow?.ChannelsJson);
                    // Issue #660: a type this person switched off reaches them on no channel
                    if (NotificationTypes.IsMuted(prefRow?.MutedNotificationTypes, evt.EventType))
                    {
                        continue;
                    }

                    var inAppExplicit = explicitChannels is not null && explicitChannels.Contains("in_app");
                    var storeInApp = !emailOnly && (prefs.InApp || inAppExplicit || urgent);
                    // Issue #665: left for the morning digest, unless urgent or an email was asked for. Never without a
                    // bell entry, which is what the digest lists
                    var holdEmail = digestOn && storeInApp && prefs.Email && (prefRow?.IsMorningSummaryEnabled ?? true)
                        && NotificationTypes.CanMute(evt.EventType)
                        && explicitChannels?.Contains("email") != true && explicitChannels?.Contains("smtp") != true;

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

                    var dispatchCtx = new NotificationDispatchContext(notification, recipient, prefs, explicitChannels,
                        ReadString(root, "emailText"), ReadString(root, "emailHtml"));
                    foreach (var channel in inAppOnly ? Array.Empty<INotificationChannel>() : _channels)
                    {
                        if (emailOnly && channel.ChannelName != "smtp")
                        {
                            continue;
                        }

                        if (!await channel.IsConfiguredAsync(ct) && !(explicitChannels is not null && explicitChannels.Contains(channel.ChannelName)))
                        {
                            continue;
                        }

                        // Only channels that haven't reached this person yet, so a retry never sends twice
                        if (done[channel.ChannelName] is JsonValue prior && prior.GetValue<string>() != "Retrying")
                        {
                            continue;
                        }

                        if (holdEmail && channel.ChannelName == "smtp") notification.DigestPending = true;
                        var log = holdEmail && channel.ChannelName == "smtp"
                            ? new ChannelDeliveryLog(channel.ChannelName, "Skipped", now, "Held for the daily digest")
                            : await channel.SendAsync(dispatchCtx, ct);
                        if (log.Status == "Failed" && log.Retryable)
                        {
                            if (lastAttempt)
                            {
                                log = log with { Detail = $"{log.Detail} (gave up after {MaxAttempts} attempts)", Retryable = false };
                            }
                            else
                            {
                                log = log with { Status = "Retrying" };
                            }
                        }

                        // The user's id, not their address: this text is shown in the admin console and kept on the event
                        var target = $"{channel.ChannelName} to user {recipientKey}";
                        if (log.Status == "Retrying")
                        {
                            stillFailing.Add($"{target}: {log.Detail}");
                        }

                        // Kept between attempts, so a final failure isn't forgotten while another channel is still retrying
                        if (log.Status == "Failed")
                        {
                            failures[target] = log.Detail;
                        }
                        else
                        {
                            failures.Remove(target);
                            failures.Remove($"{channel.ChannelName} to {recipient.Email}"); // the key before this change
                        }

                        done[channel.ChannelName] = log.Status;
                        logs.RemoveAll(l => l.Channel == channel.ChannelName);
                        logs.Add(log);
                    }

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

                if (recipients.Count == 0)
                {
                    // Issue #492: nobody active to send to (e.g. a since-deactivated user), so nothing is sent rather than
                    // widening it to every Admin and Lead. Not dead-lettered: a retry can't help.
                    evt.Status = "Processed";
                    evt.LastError = NoRecipientReason;
                    evt.ProcessedAt = DateTimeOffset.UtcNow;
                    db.AuditLogs.Add(new SharedAuditLog
                    {
                        Id = Guid.NewGuid(),
                        SourceApp = "notification",
                        Action = "NotificationSkipped",
                        EntitySchema = "platform",
                        EntityTable = "outbox_events",
                        EntityId = evt.Id,
                        DiffJson = JsonSerializer.Serialize(new { evt.EventType, title, reason = NoRecipientReason }, JsonOptions),
                        OccurredAt = DateTimeOffset.UtcNow
                    });
                    logger.LogWarning("Outbox event {EventId} ({EventType}) skipped: {Reason}", evt.Id, evt.EventType, NoRecipientReason);
                }
                else if (stillFailing.Count > 0)
                {
                    // Issue #28: a channel that may work later keeps the event Pending, with back-off
                    evt.RetryCount++;
                    evt.LastError = Truncate(string.Join("; ", stillFailing), 2000);
                    evt.NextAttemptAt = DateTimeOffset.UtcNow.Add(BackoffAfter(evt.RetryCount));
                    logger.LogWarning("Outbox event {EventId} will be retried (attempt {RetryCount}): {Error}", evt.Id, evt.RetryCount, evt.LastError);
                }
                else if (failures.Count > 0)
                {
                    // Issue #28: refused or out of attempts. Kept as DeadLetter so the admin console's count shows it,
                    // with the failed channels marked so that a manual retry sends them again
                    evt.RetryCount++;
                    evt.Status = "DeadLetter";
                    evt.LastError = Truncate(string.Join("; ", failures.Select(f => $"{f.Key}: {f.Value}")), 2000);
                    evt.ProcessedAt = DateTimeOffset.UtcNow;
                    foreach (var channelsDone in reached.Select(r => r.Value).OfType<JsonObject>())
                    {
                        foreach (var name in channelsDone.Where(c => c.Value?.GetValue<string>() == "Failed").Select(c => c.Key).ToList())
                        {
                            channelsDone[name] = "Retrying";
                        }
                    }

                    logger.LogError("Outbox event {EventId} dead-lettered after {RetryCount} attempts: {Error}", evt.Id, evt.RetryCount, evt.LastError);
                }
                else
                {
                    evt.Status = "Processed";
                    evt.LastError = null;
                    evt.ProcessedAt = DateTimeOffset.UtcNow;
                    processedCount++;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                evt.RetryCount++;
                evt.LastError = Truncate(ex.Message, 2000);
                evt.Status = evt.RetryCount >= MaxAttempts ? "DeadLetter" : "Pending";
                evt.NextAttemptAt = DateTimeOffset.UtcNow.Add(BackoffAfter(evt.RetryCount));
                logger.LogWarning(ex, "Failed to process outbox event {EventId} (attempt {RetryCount})", evt.Id, evt.RetryCount);
            }

            if (payload is not null)
            {
                state["recipients"] = reached;
                state["failures"] = failures;
                payload[DeliveryStateKey] = state;
                evt.PayloadJson = payload.ToJsonString();
            }

            // Saved per event: a replica stopped mid-batch must not leave the next one to send it all again
            await db.SaveChangesAsync(ct);
        }

        return processedCount;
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
