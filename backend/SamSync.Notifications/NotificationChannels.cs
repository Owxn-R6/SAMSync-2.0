using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Notifications;

public sealed record NotificationChannelPreferences(
    bool InApp = true,
    bool Email = false,
    bool Teams = false)
{
    public static NotificationChannelPreferences Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new NotificationChannelPreferences();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new NotificationChannelPreferences();
            }

            var inApp = ReadBool(doc.RootElement, "inApp", true);
            var email = ReadBool(doc.RootElement, "email", false);
            var teams = ReadBool(doc.RootElement, "teams", false);
            return new NotificationChannelPreferences(inApp, email, teams);
        }
        catch
        {
            return new NotificationChannelPreferences();
        }
    }

    private static bool ReadBool(JsonElement root, string name, bool fallback)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.True) return true;
                if (prop.Value.ValueKind == JsonValueKind.False) return false;
            }
        }

        return fallback;
    }
}

/// <summary>
/// One channel's attempt for one recipient. <see cref="Retryable"/> marks a failure that may work later
/// (timeouts, HTTP 5xx/408/429, SMTP busy): the outbox worker tries that channel again with back-off and
/// dead-letters the event once it runs out of attempts (issue #28). Other failures are final.
/// </summary>
public sealed record ChannelDeliveryLog(
    string Channel,
    string Status,
    DateTimeOffset At,
    string? Detail = null,
    bool Retryable = false);

public static class DeliveryFailures
{
    /// <summary>HTTP answers worth trying again: the server was busy or briefly unavailable.</summary>
    public static bool IsTransient(HttpStatusCode status) =>
        (int)status >= 500 || status == HttpStatusCode.RequestTimeout || status == HttpStatusCode.TooManyRequests;

    /// <summary>SMTP 4xx replies are temporary by definition (RFC 5321); 5xx are permanent.</summary>
    public static bool IsTransient(SmtpStatusCode status) => (int)status >= 400 && (int)status < 500;

    /// <summary>Network trouble and timeouts are worth trying again; anything else (bad address, bad config) isn't.</summary>
    public static bool IsTransient(Exception ex) => ex switch
    {
        SmtpFailedRecipientException r => IsTransient(r.StatusCode),
        SmtpException s => s.StatusCode == SmtpStatusCode.GeneralFailure || IsTransient(s.StatusCode) ||
                           s.InnerException is IOException or System.Net.Sockets.SocketException,
        HttpRequestException => true,
        TaskCanceledException => true, // HttpClient timeout
        TimeoutException => true,
        IOException => true,
        System.Net.Sockets.SocketException => true,
        _ => false,
    };
}

public sealed record NotificationDispatchContext(
    PlatformNotification Notification,
    SharedUser Recipient,
    NotificationChannelPreferences Preferences,
    IReadOnlySet<string>? ExplicitChannels);

public interface INotificationChannel
{
    string ChannelName { get; }
    bool IsConfigured { get; }
    Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct);
}

public sealed class NotificationBroadcaster
{
    private readonly ConcurrentDictionary<Guid, long> _userVersions = new();

    public void NotifyUser(Guid userId)
        => _userVersions.AddOrUpdate(userId, 1, static (_, current) => current + 1);

    public long GetVersion(Guid userId)
        => _userVersions.TryGetValue(userId, out var version) ? version : 0;
}

public sealed class WebhookNotificationChannel(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<WebhookNotificationChannel> logger) : INotificationChannel
{
    private readonly string? _webhookUrl = configuration["NOTIFICATION_WEBHOOK_URL"]?.Trim();

    public string ChannelName => "webhook";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_webhookUrl);

    public async Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (!IsConfigured)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "NOTIFICATION_WEBHOOK_URL not configured");
        }

        var explicitlyRequested = ctx.ExplicitChannels is not null &&
                                  (ctx.ExplicitChannels.Contains("webhook") || ctx.ExplicitChannels.Contains("teams"));
        if (!explicitlyRequested && !ctx.Preferences.Teams)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "Disabled in user preferences");
        }

        try
        {
            var client = httpClientFactory.CreateClient("notification-webhook");
            var payload = new
            {
                title = ctx.Notification.Title,
                text = $"{ctx.Notification.Title}: {ctx.Notification.Message}",
                message = ctx.Notification.Message,
                sourceApp = ctx.Notification.SourceApp,
                eventType = ctx.Notification.EventType,
                recipientEmail = ctx.Recipient.Email,
                recipientName = ctx.Recipient.FullName,
                deepLinkUrl = ctx.Notification.DeepLinkUrl,
                occurredAt = ctx.Notification.CreatedAt
            };

            using var response = await client.PostAsJsonAsync(_webhookUrl!, payload, ct);
            if (response.IsSuccessStatusCode)
            {
                return new ChannelDeliveryLog(ChannelName, "Delivered", DateTimeOffset.UtcNow, $"HTTP {(int)response.StatusCode}");
            }

            var err = $"HTTP {(int)response.StatusCode}";
            logger.LogWarning("Webhook notification delivery returned {StatusCode} for event {EventType}", (int)response.StatusCode, ctx.Notification.EventType);
            return new ChannelDeliveryLog(ChannelName, "Failed", DateTimeOffset.UtcNow, err,
                Retryable: DeliveryFailures.IsTransient(response.StatusCode));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Webhook notification delivery failed for notification {NotificationId}", ctx.Notification.Id);
            return new ChannelDeliveryLog(ChannelName, "Failed", DateTimeOffset.UtcNow, ex.Message,
                Retryable: DeliveryFailures.IsTransient(ex));
        }
    }
}

public sealed class SmtpNotificationChannel(
    IConfiguration configuration,
    ILogger<SmtpNotificationChannel> logger) : INotificationChannel
{
    private readonly string? _host = configuration["SMTP_HOST"]?.Trim();
    private readonly int _port = int.TryParse(configuration["SMTP_PORT"], out var p) && p > 0 ? p : 587;
    private readonly string? _user = configuration["SMTP_USER"]?.Trim();
    private readonly string? _pass = configuration["SMTP_PASS"];
    private readonly string _from = string.IsNullOrWhiteSpace(configuration["SMTP_FROM"])
        ? "samsync-dev@localhost"
        : configuration["SMTP_FROM"]!.Trim();
    private readonly bool _useSsl = !bool.TryParse(configuration["SMTP_USE_SSL"], out var ssl) || ssl;

    public string ChannelName => "smtp";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_host);

    public async Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (!IsConfigured)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "SMTP_HOST not configured");
        }

        var explicitlyRequested = ctx.ExplicitChannels is not null &&
                                  (ctx.ExplicitChannels.Contains("email") || ctx.ExplicitChannels.Contains("smtp"));
        if (!explicitlyRequested && !ctx.Preferences.Email)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "Disabled in user preferences");
        }

        if (string.IsNullOrWhiteSpace(ctx.Recipient.Email))
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "Recipient email address is empty");
        }

        try
        {
            using var client = new SmtpClient(_host!, _port)
            {
                EnableSsl = _useSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 10_000
            };

            if (!string.IsNullOrWhiteSpace(_user))
            {
                client.Credentials = new NetworkCredential(_user, _pass ?? string.Empty);
            }

            using var mail = new MailMessage(_from, ctx.Recipient.Email)
            {
                Subject = $"[SAMSync] {ctx.Notification.Title}",
                Body = string.IsNullOrWhiteSpace(ctx.Notification.DeepLinkUrl)
                    ? ctx.Notification.Message
                    : $"{ctx.Notification.Message}\n\nLink: {ctx.Notification.DeepLinkUrl}",
                IsBodyHtml = false
            };

            await client.SendMailAsync(mail, ct);
            return new ChannelDeliveryLog(ChannelName, "Delivered", DateTimeOffset.UtcNow, $"Sent to {ctx.Recipient.Email}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "SMTP notification delivery failed for notification {NotificationId}", ctx.Notification.Id);
            return new ChannelDeliveryLog(ChannelName, "Failed", DateTimeOffset.UtcNow, ex.Message,
                Retryable: DeliveryFailures.IsTransient(ex));
        }
    }
}
