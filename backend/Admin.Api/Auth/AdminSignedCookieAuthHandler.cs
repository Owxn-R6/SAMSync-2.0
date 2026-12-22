using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;

namespace Admin.Api.Auth;

/// <summary>
/// Validates the shared HMAC-SHA256 samsync_session cookie against shared.users.
/// Unlike app APIs, Admin Console always authenticates the actor account itself and
/// ignores impersonation target claims so an Admin session never drops privileges here.
/// </summary>
public sealed class AdminSignedCookieAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SignedCookieAuth";
    /// <summary>Issue #12: set while the signed-in person still has a temporary password. See MustChangePasswordMiddleware.</summary>
    public const string MustChangePasswordClaim = "must_change_password";
    public const string CookieName = "samsync_session";

    private sealed record SessionTokenPayload(
        Guid UserId,
        string Email,
        long ExpiresAtUnix,
        bool RememberMe = false,
        Guid? ImpersonatingUserId = null,
        Guid? ImpersonationSessionId = null,
        int SessionVersion = 0);

    public static void IssueSessionCookie(
        HttpContext httpContext,
        IConfiguration config,
        Guid userId,
        string email,
        bool rememberMe = false,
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
            SessionVersion: sessionVersion);
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var payloadB64 = Base64Url.EncodeToString(payloadBytes);

        using var hmac = new HMACSHA256(keyBytes);
        var sigBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64));
        var token = $"{payloadB64}.{Base64Url.EncodeToString(sigBytes)}";

        httpContext.Response.Cookies.Append(
            CookieName,
            token,
            BuildCookieOptions(httpContext, rememberMe ? expiresAt : null));
    }

    public static void ClearSessionCookie(HttpContext httpContext)
    {
        httpContext.Response.Cookies.Delete(
            CookieName,
            BuildCookieOptions(httpContext, expiresAt: null));
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrWhiteSpace(token))
        {
            return AuthenticateResult.NoResult();
        }

        byte[] keyBytes;
        try
        {
            keyBytes = GetSigningKeyBytes(configuration);
        }
        catch (InvalidOperationException ex)
        {
            Logger.LogWarning(ex, "Session validation skipped because AUTH_SIGNING_KEY is not properly configured.");
            return AuthenticateResult.NoResult();
        }

        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return AuthenticateResult.NoResult();
        }

        byte[] payloadBytes;
        byte[] providedSig;
        try
        {
            payloadBytes = Base64Url.DecodeFromChars(parts[0]);
            providedSig = Base64Url.DecodeFromChars(parts[1]);
        }
        catch (FormatException)
        {
            return AuthenticateResult.NoResult();
        }

        using var hmac = new HMACSHA256(keyBytes);
        var expectedSig = hmac.ComputeHash(Encoding.UTF8.GetBytes(parts[0]));
        if (!CryptographicOperations.FixedTimeEquals(providedSig, expectedSig))
        {
            return AuthenticateResult.NoResult();
        }

        SessionTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SessionTokenPayload>(payloadBytes);
        }
        catch (JsonException)
        {
            return AuthenticateResult.NoResult();
        }

        if (payload is null || payload.ExpiresAtUnix <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            return AuthenticateResult.NoResult();
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<PlatformDbContext>();
        if (db is null)
        {
            return AuthenticateResult.NoResult();
        }

        var actorUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(
                u => u.Id == payload.UserId && u.IsActive && u.ArchivedAt == null,
                Context.RequestAborted);

        // A cookie from before the last sign-out (or role change, reset, deactivation) is refused. A cookie with no version is 0.
        if (actorUser is null || actorUser.SessionVersion != payload.SessionVersion)
        {
            return AuthenticateResult.NoResult();
        }

        // The same rules as SAMSync's SignedCookieAuthHandler: a password change or reset signs out older sessions.
        var cred = await db.LocalCredentials.AsNoTracking()
            .Where(c => c.UserId == actorUser.Id)
            .Select(c => new { c.PasswordUpdatedAt, c.MustChangePassword })
            .FirstOrDefaultAsync(Context.RequestAborted);
        if (cred is not null &&
            SessionCookieRules.IssuedBeforePasswordChange(payload.ExpiresAtUnix, payload.RememberMe, cred.PasswordUpdatedAt))
        {
            return AuthenticateResult.NoResult();
        }

        var actorRole = AdminPolicies.AllRoles.FirstOrDefault(
                            r => string.Equals(r, actorUser.AppRole, StringComparison.OrdinalIgnoreCase))
                        ?? "ReadOnly";

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, actorUser.Id.ToString()),
            new(ClaimTypes.Name, actorUser.FullName),
            new(ClaimTypes.Email, actorUser.Email),
            new(ClaimTypes.Role, actorRole),
            new("app_role", actorRole),
            new("remember_me", payload.RememberMe ? "true" : "false"),
        };

        // Issue #12: read on every request, so changing the password lifts the block at once without a new cookie.
        if (cred?.MustChangePassword == true)
        {
            claims.Add(new Claim(MustChangePasswordClaim, "true"));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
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
