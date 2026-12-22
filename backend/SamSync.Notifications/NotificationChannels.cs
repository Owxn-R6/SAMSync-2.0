using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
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
    IReadOnlySet<string>? ExplicitChannels,
    string? EmailText = null,
    string? EmailHtml = null);

public interface INotificationChannel
{
    string ChannelName { get; }
    Task<bool> IsConfiguredAsync(CancellationToken ct = default);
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
    ILogger<WebhookNotificationChannel> logger,
    IServiceScopeFactory? scopes = null) : INotificationChannel
{
    private readonly string? _envUrl = configuration["NOTIFICATION_WEBHOOK_URL"]?.Trim();
    private bool _warned;

    public string ChannelName => "webhook";

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default)
    {
        try
        {
            return (await TargetAsync(ct)).Url is not null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return true; // set up, but unreadable right now: SendAsync reports why and retries
        }
    }

    // The Admin console connection; NOTIFICATION_WEBHOOK_URL only while none has been added there.
    private async Task<(string? Url, bool FromAdmin)> TargetAsync(CancellationToken ct)
    {
        if (scopes is not null)
        {
            using var scope = scopes.CreateScope();
            var admin = await AdminConnections.FindAsync(scope.ServiceProvider, NotificationWebhookConnectorAdapter.Platform, ct: ct);
            if (admin is not null) return (admin.Credentials?.ApiKey?.Trim(), true);
        }

        if (string.IsNullOrWhiteSpace(_envUrl)) return (null, false);
        if (!_warned)
        {
            _warned = true;
            logger.LogWarning("NOTIFICATION_WEBHOOK_URL is deprecated: add the webhook in the Admin console (Connections).");
        }
        return (_envUrl, false);
    }

    public async Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        string? url;
        bool fromAdmin;
        try
        {
            (url, fromAdmin) = await TargetAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Couldn't read the webhook connection: {Error}", ex.GetType().Name);
            return new ChannelDeliveryLog(ChannelName, "Failed", now, "Couldn't read the webhook connection", Retryable: true);
        }

        if (url is null)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "No webhook connection in the Admin console");
        }

        var explicitlyRequested = ctx.ExplicitChannels is not null &&
                                  (ctx.ExplicitChannels.Contains("webhook") || ctx.ExplicitChannels.Contains("teams"));
        if (!explicitlyRequested && !ctx.Preferences.Teams)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "Disabled in user preferences");
        }

        try
        {
            // An address typed by an admin goes through the same outbound checks as every connector
            var target = url;
            HttpClient client;
            using var checkScope = fromAdmin ? scopes!.CreateScope() : null;
            if (checkScope is not null)
            {
                var validated = await checkScope.ServiceProvider.GetRequiredService<OutboundUrlValidator>().ValidateAsync(url, ct);
                client = checkScope.ServiceProvider.GetRequiredService<IConnectorHttpClientFactory>().CreateClient(validated, TimeSpan.FromSeconds(15));
            }
            else
            {
                client = httpClientFactory.CreateClient("notification-webhook");
            }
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

            using var response = await client.PostAsJsonAsync(target, payload, ct);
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
            var error = SecretScrubber.Scrub(ex.Message, url);
            logger.LogWarning("Webhook notification delivery failed for notification {NotificationId}: {Error}", ctx.Notification.Id, error);
            return new ChannelDeliveryLog(ChannelName, "Failed", DateTimeOffset.UtcNow, error,
                Retryable: DeliveryFailures.IsTransient(ex));
        }
    }
}

public sealed record SmtpSettings(string Host, int Port, string? User, string? Password, string From, bool UseSsl);

public sealed class SmtpNotificationChannel(
    IConfiguration configuration,
    ILogger<SmtpNotificationChannel> logger,
    IServiceScopeFactory? scopes = null) : INotificationChannel
{
    private const string DefaultFrom = "samsync-dev@localhost";
    private bool _warned;

    public string ChannelName => "smtp";

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default)
    {
        try
        {
            return await SettingsAsync(ct) is not null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return true; // set up, but unreadable right now: SendAsync reports why and retries
        }
    }

    /// <summary>The Admin console connection; the SMTP_* variables only while none has been added there.</summary>
    public async Task<SmtpSettings?> SettingsAsync(CancellationToken ct = default)
    {
        if (scopes is not null)
        {
            using var scope = scopes.CreateScope();
            var admin = await AdminConnections.FindAsync(scope.ServiceProvider, SmtpConnectorAdapter.Platform, ct: ct);
            if (admin is not null)
            {
                var c = admin.Connection;
                if (!c.IsEnabled || !Uri.TryCreate(c.BaseUrl, UriKind.Absolute, out var uri)) return null;
                var useSsl = true;
                using (var meta = JsonDocument.Parse(string.IsNullOrWhiteSpace(c.MetadataJson) ? "{}" : c.MetadataJson))
                {
                    if (meta.RootElement.TryGetProperty("useSsl", out var v) && v.ValueKind == JsonValueKind.False) useSsl = false;
                }
                return new SmtpSettings(uri.Host, uri.Port > 0 ? uri.Port : 587, admin.Credentials?.Username,
                    admin.Credentials?.Password, c.TenantOrSiteKey ?? DefaultFrom, useSsl);
            }
        }

        var host = configuration["SMTP_HOST"]?.Trim();
        if (string.IsNullOrWhiteSpace(host)) return null;
        if (!_warned)
        {
            _warned = true;
            logger.LogWarning("The SMTP_* settings are deprecated: add the email server in the Admin console (Connections).");
        }
        return new SmtpSettings(
            host,
            int.TryParse(configuration["SMTP_PORT"], out var p) && p > 0 ? p : 587,
            configuration["SMTP_USER"]?.Trim(),
            configuration["SMTP_PASS"],
            string.IsNullOrWhiteSpace(configuration["SMTP_FROM"]) ? DefaultFrom : configuration["SMTP_FROM"]!.Trim(),
            !bool.TryParse(configuration["SMTP_USE_SSL"], out var ssl) || ssl);
    }

    public async Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        SmtpSettings? smtp;
        try
        {
            smtp = await SettingsAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Couldn't read the email connection: {Error}", ex.GetType().Name);
            return new ChannelDeliveryLog(ChannelName, "Failed", now, "Couldn't read the email connection", Retryable: true);
        }

        if (smtp is null)
        {
            return new ChannelDeliveryLog(ChannelName, "Skipped", now, "No email connection in the Admin console");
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
            using var client = new SmtpClient(smtp.Host, smtp.Port)
            {
                EnableSsl = smtp.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 10_000
            };

            if (!string.IsNullOrWhiteSpace(smtp.User))
            {
                client.Credentials = new NetworkCredential(smtp.User, smtp.Password ?? string.Empty);
            }

            using var mail = new MailMessage(smtp.From, ctx.Recipient.Email)
            {
                Subject = $"[SAMSync] {ctx.Notification.Title}",
                Body = ctx.EmailText ?? (string.IsNullOrWhiteSpace(ctx.Notification.DeepLinkUrl)
                    ? ctx.Notification.Message
                    : $"{ctx.Notification.Message}\n\nLink: {ctx.Notification.DeepLinkUrl}"),
                IsBodyHtml = false
            };
            if (ctx.EmailHtml is not null)
            {
                mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(ctx.EmailHtml, null, "text/html"));
            }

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
