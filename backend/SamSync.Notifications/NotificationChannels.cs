using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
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

    /// <summary>Network trouble and timeouts are worth trying again; anything else (bad address, bad config, sign-in refused) isn't.</summary>
    public static bool IsTransient(Exception ex) => ex switch
    {
        SmtpCommandException c => IsTransient(c.StatusCode),
        SmtpProtocolException => true,
        ServiceNotConnectedException => true,
        AuthenticationException => false,
        SslHandshakeException => false,
        HttpRequestException => true,
        TaskCanceledException => true, // HttpClient timeout
        TimeoutException => true,
        IOException => true,
        System.Net.Sockets.SocketException => true,
        _ => false,
    };

    /// <summary>What went wrong, in fixed words: never the server's own message, which can carry an address or a secret.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        SmtpCommandException c => $"The email server refused it (SMTP {(int)c.StatusCode})",
        AuthenticationException => "The email server refused the sign-in",
        SslHandshakeException => "The secure connection to the email server failed",
        ParseException => "An address isn't valid",
        _ => $"Couldn't reach the email server ({ex.GetType().Name})",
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

        if (NotificationTargets.IsServiceNow(url))
        {
            return new ChannelDeliveryLog(ChannelName, "Failed", now, NotificationTargets.ServiceNowRefused);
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

/// <summary>
/// Email through MailKit, only with the Admin console's email connection: with none switched on, nothing is sent (issue #28).
/// One connection is kept open and reused between emails, and opened again when the server has dropped it or the settings change.
/// </summary>
public sealed class SmtpNotificationChannel(
    ILogger<SmtpNotificationChannel> logger,
    IServiceScopeFactory? scopes = null,
    Func<ISmtpClient>? clientFactory = null) : INotificationChannel, IDisposable
{
    private const string DefaultFrom = "samsync-dev@localhost";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ISmtpClient? _client;
    private SmtpSettings? _clientSettings;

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

    /// <summary>The Admin console's switched-on email connection, or null. The old SMTP_* variables are no longer read.</summary>
    public async Task<SmtpSettings?> SettingsAsync(CancellationToken ct = default)
    {
        if (scopes is null) return null;

        using var scope = scopes.CreateScope();
        var admin = await AdminConnections.FindAsync(scope.ServiceProvider, SmtpConnectorAdapter.Platform, ct: ct);
        if (admin is null) return null;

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

        // ServiceNow turns email it receives into records, so neither its mail servers nor its addresses are ever used
        if (NotificationTargets.IsServiceNow(smtp.Host) || NotificationTargets.IsServiceNow(ctx.Recipient.Email))
        {
            return new ChannelDeliveryLog(ChannelName, "Failed", now, NotificationTargets.ServiceNowRefused);
        }

        try
        {
            using var mail = new MimeMessage();
            mail.From.Add(MailboxAddress.Parse(smtp.From));
            mail.To.Add(MailboxAddress.Parse(ctx.Recipient.Email));
            mail.Subject = $"[Sync] {ctx.Notification.Title}";
            mail.Body = new BodyBuilder
            {
                TextBody = ctx.EmailText ?? (string.IsNullOrWhiteSpace(ctx.Notification.DeepLinkUrl)
                    ? ctx.Notification.Message
                    : $"{ctx.Notification.Message}\n\nLink: {ctx.Notification.DeepLinkUrl}"),
                HtmlBody = ctx.EmailHtml,
            }.ToMessageBody();

            await SendOverSmtpAsync(smtp, mail, ct);

            return new ChannelDeliveryLog(ChannelName, "Delivered", DateTimeOffset.UtcNow, "Sent");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The server's own words can repeat the address, so only a fixed description is kept and logged
            var detail = DeliveryFailures.Describe(ex);
            logger.LogWarning("Email delivery failed for notification {NotificationId}: {Detail}", ctx.Notification.Id, detail);
            return new ChannelDeliveryLog(ChannelName, "Failed", DateTimeOffset.UtcNow, detail, Retryable: DeliveryFailures.IsTransient(ex));
        }
    }

    public async Task<ChannelDeliveryLog> SendDirectEmailAsync(
        IReadOnlyList<string> to,
        IReadOnlyList<string> cc,
        string? replyTo,
        string subject,
        string text,
        CancellationToken ct)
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

        if (to.Count == 0)
        {
            return new ChannelDeliveryLog(ChannelName, "Failed", now, "At least one recipient address is required");
        }

        // ServiceNow turns email it receives into records, so neither its mail servers nor its addresses are ever used
        if (NotificationTargets.IsServiceNow(smtp.Host) ||
            NotificationTargets.IsServiceNow(smtp.From) ||
            to.Any(NotificationTargets.IsServiceNow) ||
            cc.Any(NotificationTargets.IsServiceNow) ||
            (!string.IsNullOrWhiteSpace(replyTo) && NotificationTargets.IsServiceNow(replyTo)))
        {
            return new ChannelDeliveryLog(ChannelName, "Failed", now, NotificationTargets.ServiceNowRefused);
        }

        try
        {
            using var mail = new MimeMessage();
            mail.From.Add(MailboxAddress.Parse(smtp.From));
            foreach (var addr in to) mail.To.Add(MailboxAddress.Parse(addr));
            foreach (var addr in cc) mail.Cc.Add(MailboxAddress.Parse(addr));
            if (!string.IsNullOrWhiteSpace(replyTo)) mail.ReplyTo.Add(MailboxAddress.Parse(replyTo.Trim()));
            mail.Subject = subject;
            mail.Body = new BodyBuilder { TextBody = text }.ToMessageBody();

            await SendOverSmtpAsync(smtp, mail, ct);

            return new ChannelDeliveryLog(ChannelName, "Delivered", DateTimeOffset.UtcNow, "Sent");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Never log or store raw personal email addresses in failure details
            var detail = DeliveryFailures.Describe(ex);
            logger.LogWarning("Direct email delivery failed: {Detail}", detail);
            return new ChannelDeliveryLog(ChannelName, "Failed", DateTimeOffset.UtcNow, detail, Retryable: DeliveryFailures.IsTransient(ex));
        }
    }

    private async Task SendOverSmtpAsync(SmtpSettings smtp, MimeMessage mail, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var client = await ConnectedAsync(smtp, ct);
            await client.SendAsync(mail, ct);
        }
        catch
        {
            Drop(); // the next email starts on a fresh connection
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ISmtpClient> ConnectedAsync(SmtpSettings smtp, CancellationToken ct)
    {
        if (_client is { IsConnected: true } && _clientSettings == smtp)
        {
            try
            {
                await _client.NoOpAsync(ct);
                return _client;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Servers close idle connections: open a new one below
            }
        }

        Drop();
        var client = clientFactory?.Invoke() ?? new SmtpClient();
        try
        {
            client.Timeout = 10_000;
            // Port 465 is TLS from the start; otherwise STARTTLS, required unless the connection turns SSL off
            var security = !smtp.UseSsl ? SecureSocketOptions.StartTlsWhenAvailable
                : smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(smtp.Host, smtp.Port, security, ct);
            if (!string.IsNullOrWhiteSpace(smtp.User))
            {
                await client.AuthenticateAsync(smtp.User, smtp.Password ?? string.Empty, ct);
            }
        }
        catch
        {
            client.Dispose();
            throw;
        }

        _client = client;
        _clientSettings = smtp;
        return client;
    }

    private void Drop()
    {
        // Closed without the QUIT round trip: it's either broken already or being replaced
        _client?.Dispose();
        _client = null;
        _clientSettings = null;
    }

    public void Dispose()
    {
        Drop();
        _gate.Dispose();
    }
}

/// <summary>Owner rule: Sync never sends anything to ServiceNow, so no notification goes to one of its hosts or addresses.</summary>
public static class NotificationTargets
{
    public const string ServiceNowRefused = "Refused: Sync never sends to ServiceNow";

    /// <summary>True for a ServiceNow host, URL or email address.</summary>
    public static bool IsServiceNow(string? hostUrlOrEmail)
    {
        var value = hostUrlOrEmail?.Trim() ?? string.Empty;
        var host = Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) ? uri.Host
            : value[(value.LastIndexOf('@') + 1)..];
        host = host.TrimEnd('.').ToLowerInvariant();
        return host.EndsWith("service-now.com", StringComparison.Ordinal) ||
               host.EndsWith("servicenow.com", StringComparison.Ordinal) ||
               host.EndsWith("servicenowservices.com", StringComparison.Ordinal);
    }
}
