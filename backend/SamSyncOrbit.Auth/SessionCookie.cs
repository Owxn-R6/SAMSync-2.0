using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Auth;

/// <summary>The signed samsync_session cookie's contents. Field names are the wire format ORBIT reads too.</summary>
public sealed record SessionTokenPayload(
    Guid UserId,
    string Email,
    long ExpiresAtUnix,
    bool RememberMe = false,
    Guid? ImpersonatingUserId = null,
    Guid? ImpersonationSessionId = null,
    int SessionVersion = 0);

/// <summary>
/// Writing, reading and revocation checks for the shared samsync_session cookie, used by SAMSync's and the Admin API's
/// cookie handlers. What a valid cookie then lets somebody do (impersonation, roles) stays in each handler.
/// KEEP IN STEP with orbit/src/Orbit.Web/SamSyncLogin.cs (Who, Bake).
/// </summary>
public static class SessionCookie
{
    public const string CookieName = "samsync_session";
    /// <summary>Issue #12: set while the signed-in person still has a temporary password. See MustChangePasswordMiddleware.</summary>
    public const string MustChangePasswordClaim = "must_change_password";

    public static void Issue(
        HttpContext httpContext,
        IConfiguration config,
        Guid userId,
        string email,
        bool rememberMe = false,
        Guid? impersonatingUserId = null,
        Guid? impersonationSessionId = null,
        int sessionVersion = 0)
    {
        var keyBytes = GetSigningKeyBytes(config);
        var lifetime = rememberMe ? SessionCookieRules.RememberMeLifetime : SessionCookieRules.DefaultLifetime;
        var expiresAt = DateTimeOffset.UtcNow.Add(lifetime);
        var payload = new SessionTokenPayload(
            userId,
            email,
            expiresAt.ToUnixTimeSeconds(),
            rememberMe,
            impersonatingUserId,
            impersonationSessionId,
            sessionVersion);
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var payloadB64 = Base64Url.EncodeToString(payloadBytes);

        var sigBytes = TokenKeys.Sign(keyBytes, TokenKeys.Session, payloadB64);
        var token = $"{payloadB64}.{Base64Url.EncodeToString(sigBytes)}";

        httpContext.Response.Cookies.Append(
            CookieName,
            token,
            BuildCookieOptions(httpContext, rememberMe ? expiresAt : null));
    }

    public static void Clear(HttpContext httpContext)
    {
        httpContext.Response.Cookies.Delete(
            CookieName,
            BuildCookieOptions(httpContext, expiresAt: null));
    }

    /// <summary>
    /// The payload of a correctly signed, unexpired token, or null. Throws <see cref="InvalidOperationException"/> when
    /// AUTH_SIGNING_KEY is missing or short, so the caller can log it.
    /// </summary>
    public static SessionTokenPayload? Read(string token, IConfiguration config)
    {
        var keyBytes = GetSigningKeyBytes(config);

        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return null;
        }

        byte[] providedSig;
        byte[] payloadBytes;
        try
        {
            payloadBytes = Base64Url.DecodeFromChars(parts[0]);
            providedSig = Base64Url.DecodeFromChars(parts[1]);
        }
        catch (FormatException)
        {
            return null;
        }

        if (!TokenKeys.Verify(keyBytes, TokenKeys.Session, parts[0], providedSig, TokenKeys.AcceptsLegacy(config[TokenKeys.AcceptLegacySetting])))
        {
            return null;
        }

        SessionTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SessionTokenPayload>(payloadBytes);
        }
        catch (JsonException)
        {
            return null;
        }

        return payload is null || payload.ExpiresAtUnix <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? null : payload;
    }

    /// <summary>
    /// Whether the signed-in person's session still stands, and whether they must still change a temporary password.
    /// Refused when the cookie is from before the last sign-out (or role change, reset, deactivation; a cookie with no
    /// version is 0) or from before the last password change or reset.
    /// MustChangePassword is read on every request, so changing the password lifts the block at once without a new cookie.
    /// </summary>
    public static async Task<(bool Valid, bool MustChangePassword)> CheckActorAsync(
        PlatformDbContext db, SharedUser? actor, SessionTokenPayload payload, CancellationToken ct)
    {
        if (actor is null || actor.SessionVersion != payload.SessionVersion)
        {
            return (false, false);
        }

        var cred = await db.LocalCredentials.AsNoTracking()
            .Where(c => c.UserId == actor.Id)
            .Select(c => new { c.PasswordUpdatedAt, c.MustChangePassword })
            .FirstOrDefaultAsync(ct);
        if (cred is not null &&
            SessionCookieRules.IssuedBeforePasswordChange(payload.ExpiresAtUnix, payload.RememberMe, cred.PasswordUpdatedAt))
        {
            return (false, false);
        }

        return (true, cred?.MustChangePassword == true);
    }

    private static CookieOptions BuildCookieOptions(HttpContext httpContext, DateTimeOffset? expiresAt)
    {
        var isHttps = httpContext.Request.IsHttps ||
                      string.Equals(
                          httpContext.Request.Headers["X-Forwarded-Proto"].ToString(),
                          "https",
                          StringComparison.OrdinalIgnoreCase);

        return new CookieOptions
        {
            HttpOnly = true,
            Secure = isHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
            Expires = expiresAt,
        };
    }

    private static byte[] GetSigningKeyBytes(IConfiguration config)
    {
        var signingKey = config["AUTH_SIGNING_KEY"];
        if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
        {
            throw new InvalidOperationException("AUTH_SIGNING_KEY must be set and at least 32 characters.");
        }

        return Encoding.UTF8.GetBytes(signingKey);
    }
}
