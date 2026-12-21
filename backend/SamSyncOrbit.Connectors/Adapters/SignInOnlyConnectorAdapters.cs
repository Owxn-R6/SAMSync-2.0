using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

/// <summary>
/// A platform whose sign-in can be saved and tested, but that nothing is read from yet. The test says so, so a pass is never
/// mistaken for data arriving. TO ADD reading: give the platform its own PollDatasetAsync and an entry in ConnectorDatasetCatalog.
/// </summary>
public abstract class SignInOnlyConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    protected abstract string Name { get; }

    protected abstract Task<(bool Ok, int? Status, ConnectorSsrfException? Ssrf, string? Error)> SignInAsync(ConnectorConnectionContext ctx, CancellationToken ct);

    public override async Task<ConnectorTestResult> TestConnectionAsync(ConnectorConnectionContext ctx, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        ConnectorTestResult Say(bool ok, int? status, string? message, bool blocked = false)
            => new(ok, status, (int)sw.ElapsedMilliseconds, ScrubForContext(message, ctx.Credentials), BlockedBySsrf: blocked);

        try
        {
            await UrlValidator.ValidateAsync(ctx.BaseUrl, ct);
            var (ok, status, ssrf, error) = await SignInAsync(ctx, ct);
            if (ssrf is not null) return Say(false, null, ssrf.Message, blocked: true);
            return ok
                ? Say(true, status, $"{Name} accepted the sign-in. Nothing is read from {Name} yet.")
                : Say(false, status, error ?? $"{Name} did not accept the sign-in.");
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
        => Task.FromResult(new ConnectorPollResult(false, [], request.Watermark, null, $"Nothing is read from {Name} yet."));
}

/// <summary>
/// Flexera One Cloud Cost Optimization. Signs in like the rest of Flexera One, with a service account at the region's own sign-in
/// address (https://login.flexera.eu/oidc/token and so on), which the admin console fills in as the token URL.
/// </summary>
public sealed class FlexeraCcoConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : SignInOnlyConnectorAdapter(urlValidator, httpClientFactory)
{
    public const string Platform = "FlexeraCCO";

    public override string PlatformType => Platform;
    protected override string Name => "Flexera CCO";

    protected override async Task<(bool Ok, int? Status, ConnectorSsrfException? Ssrf, string? Error)> SignInAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        var (token, ssrf, error, status) = await ResolveAuthAsync(ctx with { AuthMode = "OAuthClientCredentials" }, "/oidc/token", ct);
        return (error is null && !string.IsNullOrWhiteSpace(token), status ?? (error is null ? 200 : null), ssrf, error);
    }
}

/// <summary>
/// Xensam (Xupervisor). An API account's email and password, plus an API key, are swapped for a session at /api/v2/user/session.
/// CAREFUL: Xensam's API guide is for customers only. The address comes from other vendors' published connectors, and the key's header
/// name from the API product that address pattern belongs to (DreamFactory). Check both against a real Xensam account.
/// </summary>
public sealed class XensamConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : SignInOnlyConnectorAdapter(urlValidator, httpClientFactory)
{
    public const string Platform = "Xensam";

    public override string PlatformType => Platform;
    protected override string Name => "Xensam";

    protected override async Task<(bool Ok, int? Status, ConnectorSsrfException? Ssrf, string? Error)> SignInAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        var creds = ctx.Credentials;
        if (string.IsNullOrWhiteSpace(creds?.Username) || string.IsNullOrWhiteSpace(creds.Password) || string.IsNullOrWhiteSpace(creds.ApiKey))
        {
            return (false, null, null, "Xensam needs the API account's email and password, and its API key.");
        }

        // The password goes only in the body and the key only in its header
        var request = ctx with
        {
            AuthMode = "None",
            Credentials = creds with
            {
                ApiKey = null,
                BearerToken = null,
                CustomHeaders = new Dictionary<string, string> { ["X-DreamFactory-API-Key"] = creds.ApiKey.Trim() },
            },
        };
        using var content = new StringContent(
            JsonSerializer.Serialize(new { email = creds.Username.Trim(), password = creds.Password }), Encoding.UTF8, "application/json");
        var (ok, status, body, _, ssrf, error) = await SendValidatedAsync(
            request, HttpMethod.Post, CombineUrl(ctx.BaseUrl, "/api/v2/user/session"), null, content, ct);
        if (!ok) return (false, status == 0 ? null : status, ssrf, error);

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (TryGetJsonPropertyString(doc.RootElement, "session_token", "sessionToken") is not null) return (true, status, null, null);
        }
        catch (JsonException)
        {
            // A web page rather than the API: not a sign-in
        }

        return (false, status, null, "The address answered, but not with a Xensam session. Check it's the API address, not the website.");
    }
}
