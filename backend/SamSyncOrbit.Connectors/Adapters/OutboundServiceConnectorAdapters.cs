using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;

namespace SamSyncOrbit.Connectors.Adapters;

/// <summary>A service the apps send to (email, chat, AI), not one data is read from. These only add the Connections tab's Test.</summary>
public abstract class OutboundServiceConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    protected IConnectorHttpClientFactory Http { get; } = httpClientFactory ?? new ValidatedSocketsHttpClientFactory(urlValidator);

    protected abstract Task<(bool Ok, int? Status, string Message)> CheckAsync(ConnectorConnectionContext ctx, CancellationToken ct);

    public override async Task<ConnectorTestResult> TestConnectionAsync(ConnectorConnectionContext ctx, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        ConnectorTestResult Say(bool ok, int? status, string message, bool blocked = false)
            => new(ok, status, (int)sw.ElapsedMilliseconds, ScrubForContext(message, ctx.Credentials), BlockedBySsrf: blocked);
        try
        {
            var (ok, status, message) = await CheckAsync(ctx, ct);
            return Say(ok, status, message);
        }
        catch (ConnectorSsrfException ex)
        {
            return Say(false, null, ex.Message, blocked: true);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return Say(false, null, ex.Message);
        }
    }

    public override Task<ConnectorPollResult> PollDatasetAsync(ConnectorConnectionContext ctx, ConnectorPollRequest request, CancellationToken ct = default)
        => Task.FromResult(new ConnectorPollResult(false, [], request.Watermark, null, "Nothing is read from this service."));
}

/// <summary>Outgoing email. Address smtp://host:port, "from" address in TenantOrSiteKey.</summary>
public sealed class SmtpConnectorAdapter(OutboundUrlValidator urlValidator, IConnectorHttpClientFactory? httpClientFactory = null)
    : OutboundServiceConnectorAdapter(urlValidator, httpClientFactory)
{
    public const string Platform = "Smtp";
    public override string PlatformType => Platform;

    protected override async Task<(bool Ok, int? Status, string Message)> CheckAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        if (!Uri.TryCreate(ctx.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme != "smtp")
            return (false, null, "The address must look like smtp://smtp.example.com:587.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(uri.Host, uri.Port > 0 ? uri.Port : 587, timeout.Token);
        using var reader = new StreamReader(tcp.GetStream(), Encoding.ASCII);
        var greeting = await reader.ReadLineAsync(timeout.Token);
        return greeting?.StartsWith("220", StringComparison.Ordinal) == true
            ? (true, null, "The mail server answers. The sign-in is checked when an email is sent.")
            : (false, null, "The address answered, but not like a mail server.");
    }
}

/// <summary>
/// Teams or Slack incoming webhook. The whole webhook address is a secret (ApiKey); the connection's address holds only the host.
/// </summary>
public sealed class NotificationWebhookConnectorAdapter(OutboundUrlValidator urlValidator, IConnectorHttpClientFactory? httpClientFactory = null)
    : OutboundServiceConnectorAdapter(urlValidator, httpClientFactory)
{
    public const string Platform = "NotificationWebhook";
    public override string PlatformType => Platform;

    protected override async Task<(bool Ok, int? Status, string Message)> CheckAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        var url = ctx.Credentials?.ApiKey;
        if (string.IsNullOrWhiteSpace(url)) return (false, null, "Type the webhook address first.");
        if (ServiceNowHosts.IsServiceNow(url)) return (false, null, ServiceNowHosts.Refused);

        var validated = await UrlValidator.ValidateAsync(url, ct);
        using var http = Http.CreateClient(validated, TimeSpan.FromSeconds(15));
        using var content = new StringContent(JsonSerializer.Serialize(new { text = "Sync test message" }), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(validated.Uri, content, ct);
        var status = (int)response.StatusCode;
        return response.IsSuccessStatusCode
            ? (true, status, "A test message was posted.")
            : (false, status, $"The webhook answered HTTP {status}.");
    }
}

/// <summary>
/// Issue #292: an outside system that automation rules call. Like the chat webhook, the whole address is a secret (ApiKey) and the
/// connection's address holds only the host. Every call is signed with the signing secret (ClientSecret) so the receiver can check it.
/// Calls go to https only, through the outbound URL checks, and redirects are never followed.
/// </summary>
public sealed class OutgoingWebhookConnectorAdapter(OutboundUrlValidator urlValidator, IConnectorHttpClientFactory? httpClientFactory = null)
    : OutboundServiceConnectorAdapter(urlValidator, httpClientFactory)
{
    public const string Platform = "OutgoingWebhook";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    public override string PlatformType => Platform;

    /// <summary>A POST of the JSON body with X-SAMSync-Timestamp and X-SAMSync-Signature: sha256=HMAC(secret, "timestamp.body") in hex.</summary>
    public static HttpRequestMessage SignedPost(Uri uri, string body, string secret, DateTimeOffset now)
    {
        var timestamp = now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var signature = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
        var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-SAMSync-Timestamp", timestamp);
        request.Headers.Add("X-SAMSync-Signature", $"sha256={signature}");
        return request;
    }

    protected override async Task<(bool Ok, int? Status, string Message)> CheckAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        var url = ctx.Credentials?.ApiKey;
        var secret = ctx.Credentials?.ClientSecret;
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(secret)) return (false, null, "Type the webhook address and the signing secret first.");
        if (ServiceNowHosts.IsServiceNow(url)) return (false, null, ServiceNowHosts.Refused);

        var validated = await UrlValidator.ValidateAsync(url, ct);
        using var http = Http.CreateClient(validated, Timeout);
        using var request = SignedPost(validated.Uri, JsonSerializer.Serialize(new { test = true, text = "Sync test call" }), secret, DateTimeOffset.UtcNow);
        using var response = await http.SendAsync(request, ct);
        var status = (int)response.StatusCode;
        return response.IsSuccessStatusCode
            ? (true, status, "A signed test call was accepted.")
            : (false, status, $"The webhook answered HTTP {status}.");
    }
}

/// <summary>
/// Azure OpenAI for AI case summaries. Address = the resource's endpoint, TenantOrSiteKey = deployment name.
/// No key: the automation engine signs in with its managed identity, so only Azure's own hosts are accepted.
/// </summary>
public sealed class AzureOpenAiConnectorAdapter(OutboundUrlValidator urlValidator, IConnectorHttpClientFactory? httpClientFactory = null)
    : OutboundServiceConnectorAdapter(urlValidator, httpClientFactory)
{
    public const string Platform = "AzureOpenAI";
    public override string PlatformType => Platform;

    private static readonly string[] Hosts = [".openai.azure.com", ".cognitiveservices.azure.com", ".services.ai.azure.com"];

    public static bool IsAllowedEndpoint(string? url)
        => Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0
           && Hosts.Any(h => u.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase));

    protected override async Task<(bool Ok, int? Status, string Message)> CheckAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        if (!IsAllowedEndpoint(ctx.BaseUrl)) return (false, null, "The address must be an Azure OpenAI endpoint (https://<name>.openai.azure.com).");
        if (string.IsNullOrWhiteSpace(ctx.TenantOrSiteKey)) return (false, null, "Fill in the deployment name.");

        var validated = await UrlValidator.ValidateAsync(ctx.BaseUrl, ct);
        using var http = Http.CreateClient(validated, TimeSpan.FromSeconds(15));
        using var response = await http.GetAsync(validated.Uri, ct);
        return (true, (int)response.StatusCode, "The endpoint answers. The sign-in and deployment are checked when a case is summarised.");
    }
}
