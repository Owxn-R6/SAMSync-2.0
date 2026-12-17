using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Admin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// OAuth authorization-code sign-in for a connection (auth mode OAuthAuthorizationCode). An admin signs in to the
/// platform once in the browser; the platform sends them back to the Admin console with a one-time code, and the
/// automation engine swaps it for a refresh token that it stores encrypted. Polls then run as that account.
/// </summary>
public sealed partial class ConnectionsController
{
    public const string AuthorizationCodeAuthMode = "OAuthAuthorizationCode";
    private static readonly TimeSpan SignInStateLifetime = TimeSpan.FromMinutes(10);
    private static readonly byte[] DemoStateKey = RandomNumberGenerator.GetBytes(32);

    // The authorize page of each platform that supports the sign-in, relative to the connection's base URL.
    private static readonly Dictionary<string, string> AuthorizePaths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ServiceNow"] = "/oauth_auth.do",
    };

    public sealed record OAuthCallbackPayload(string? Code, string? State);

    private sealed record SignInState(Guid C, Guid? U, string R, long E, string N);

    [HttpPost("{id:guid}/oauth/start")]
    public async Task<IActionResult> StartOAuthSignIn(Guid id, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        var secretStore = services.GetService<IConnectorSecretStore>();
        if (db is null || secretStore is null)
        {
            return BadRequest(new { error = "Sign-in needs the database and the credential store." });
        }

        var conn = await db.PlatformConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null, ct);
        if (conn is null) return NotFound(new { error = "Platform connection not found." });

        if (!string.Equals(conn.AuthMode?.Trim(), AuthorizationCodeAuthMode, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { error = "Set the auth mode to OAuthAuthorizationCode and save before signing in." });
        }

        if (!AuthorizePaths.TryGetValue(conn.PlatformType, out var authorizePath))
        {
            return BadRequest(new { error = $"Sign-in is not supported for {conn.PlatformType}." });
        }

        if (!Uri.TryCreate(conn.BaseUrl?.Trim(), UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps)
        {
            return BadRequest(new { error = "The connection's base URL must be an https address." });
        }

        var creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        if (string.IsNullOrWhiteSpace(creds?.ClientId) || string.IsNullOrWhiteSpace(creds.ClientSecret))
        {
            return BadRequest(new { error = "Save the client ID and client secret on the connection before signing in." });
        }

        var redirectUri = BuildSignInRedirectUri();
        var state = ProtectSignInState(new SignInState(
            C: conn.Id,
            U: CurrentAdminId(),
            R: redirectUri,
            E: DateTimeOffset.UtcNow.Add(SignInStateLifetime).ToUnixTimeSeconds(),
            N: Convert.ToHexString(RandomNumberGenerator.GetBytes(16))));

        var authorizeUrl =
            $"{baseUri.GetLeftPart(UriPartial.Authority)}{authorizePath}" +
            $"?response_type=code" +
            $"&client_id={Uri.EscapeDataString(creds.ClientId.Trim())}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&state={Uri.EscapeDataString(state)}";

        return Ok(new { authorizeUrl, redirectUri, state });
    }

    [HttpPost("oauth/callback")]
    public async Task<IActionResult> CompleteOAuthSignIn([FromBody] OAuthCallbackPayload? payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload?.Code) || string.IsNullOrWhiteSpace(payload.State))
        {
            return BadRequest(new { error = "code and state are required." });
        }

        var state = UnprotectSignInState(payload.State);
        if (state is null)
        {
            return BadRequest(new { error = "This sign-in link is not valid or has expired. Start the sign-in again." });
        }

        if (state.U != CurrentAdminId())
        {
            return BadRequest(new { error = "This sign-in was started by a different admin. Start the sign-in again." });
        }

        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        if (!autoClient.IsConfigured)
        {
            return AutoEngineUnavailable();
        }

        string? json;
        try
        {
            json = await autoClient.ExchangeOAuthCodeJsonAsync(state.C, payload.Code.Trim(), state.R, CurrentAdminId(), ct);
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(SecretScrubber.Scrub(ex.ResponseBody, payload.Code)));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = SecretScrubber.Scrub(ex.Message, payload.Code) });
        }

        var succeeded = false;
        var message = "Sign-in failed.";
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            succeeded = doc.RootElement.TryGetProperty("succeeded", out var s) && s.ValueKind == JsonValueKind.True;
            if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
            {
                message = SecretScrubber.Scrub(m.GetString(), payload.Code);
            }
        }
        catch (JsonException)
        {
            // Reported as a failure below.
        }

        var db = services.GetService<PlatformDbContext>();
        if (db is not null)
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = CurrentAdminId(),
                SourceApp = "admin",
                Action = succeeded ? "PlatformConnectionOAuthSignedIn" : "PlatformConnectionOAuthSignInFailed",
                EntitySchema = "shared",
                EntityTable = "platform_connections",
                EntityId = state.C,
                DiffJson = JsonSerializer.Serialize(new { succeeded, message }, JsonOptions),
                OccurredAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }

        return Ok(new { connectionId = state.C, succeeded, message });
    }

    /// <summary>
    /// The Admin console's own root. The platform's OAuth app must list this exact address as its redirect URL.
    /// ADMIN_OAUTH_REDIRECT_URI overrides it, for a console behind a proxy that hides its real host.
    /// </summary>
    private string BuildSignInRedirectUri()
    {
        var configured = services.GetService<IConfiguration>()?["ADMIN_OAUTH_REDIRECT_URI"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();

        var host = Request.Host.Host;
        var isLocal = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1";
        var scheme = isLocal ? Request.Scheme : "https";
        return $"{scheme}://{Request.Host.Value}/";
    }

    private byte[] SignInStateKey()
    {
        var signingKey = services.GetService<IConfiguration>()?["AUTH_SIGNING_KEY"];
        if (string.IsNullOrWhiteSpace(signingKey)) return DemoStateKey;
        // A separate key from the cookie signature, so a state value can never pass as a session.
        return HMACSHA256.HashData(Encoding.UTF8.GetBytes(signingKey), Encoding.UTF8.GetBytes("connector-oauth-state:v1"));
    }

    private string ProtectSignInState(SignInState state)
    {
        var body = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(state));
        var sig = Base64UrlEncode(HMACSHA256.HashData(SignInStateKey(), Encoding.ASCII.GetBytes(body)));
        return $"{body}.{sig}";
    }

    private SignInState? UnprotectSignInState(string value)
    {
        var parts = value.Trim().Split('.');
        if (parts.Length != 2) return null;

        var expected = HMACSHA256.HashData(SignInStateKey(), Encoding.ASCII.GetBytes(parts[0]));
        byte[] given;
        try
        {
            given = Base64UrlDecode(parts[1]);
        }
        catch (FormatException)
        {
            return null;
        }

        if (!CryptographicOperations.FixedTimeEquals(expected, given)) return null;

        try
        {
            var state = JsonSerializer.Deserialize<SignInState>(Base64UrlDecode(parts[0]));
            if (state is null || state.C == Guid.Empty || string.IsNullOrWhiteSpace(state.R)) return null;
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() > state.E ? null : state;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return null;
        }
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + ((4 - s.Length % 4) % 4), '=');
        return Convert.FromBase64String(s);
    }
}
