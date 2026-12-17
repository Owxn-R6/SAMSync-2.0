using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Auth;

public sealed class SignedCookieAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ApiClientAuthService apiClientAuth)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SignedCookieAuth";
    public const string CookieName = "samsync_session";
    public const string AuthenticatedUserItemKey = "SamSync.AuthenticatedUser";
    public const string ImpersonatedByUserIdClaim = "impersonated_by_user_id";
    public const string ImpersonatedByEmailClaim = "impersonated_by_email";
    public const string ImpersonatedByNameClaim = "impersonated_by_name";
    public const string ImpersonatedByRoleClaim = "impersonated_by_role";
    public const string ImpersonationSessionIdClaim = "impersonation_session_id";
    /// <summary>Issue #12: set while the signed-in person still has a temporary password. See MustChangePasswordMiddleware.</summary>
    public const string MustChangePasswordClaim = "must_change_password";
    private static readonly TimeSpan DefaultSessionLifetime = TimeSpan.FromHours(8);
    private static readonly TimeSpan RememberMeLifetime = TimeSpan.FromDays(30);

    private sealed record SessionTokenPayload(
        Guid UserId,
        string Email,
        long ExpiresAtUnix,
        bool RememberMe = false,
        Guid? ImpersonatingUserId = null,
        Guid? ImpersonationSessionId = null);

    public static void IssueSessionCookie(
        HttpContext httpContext,
        IConfiguration config,
        Guid userId,
        string email,
        bool rememberMe = false,
        Guid? impersonatingUserId = null,
        Guid? impersonationSessionId = null)
    {
        var keyBytes = GetSigningKeyBytes(config);
        var lifetime = rememberMe ? RememberMeLifetime : DefaultSessionLifetime;
        var expiresAt = DateTimeOffset.UtcNow.Add(lifetime);
        var payload = new SessionTokenPayload(
            userId,
            email,
            expiresAt.ToUnixTimeSeconds(),
            rememberMe,
            impersonatingUserId,
            impersonationSessionId);
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var payloadB64 = Base64UrlEncode(payloadBytes);

        using var hmac = new HMACSHA256(keyBytes);
        var sigBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64));
        var token = $"{payloadB64}.{Base64UrlEncode(sigBytes)}";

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
        if (ApiClientAuthService.HasApiCredentials(Request))
        {
            return await apiClientAuth.AuthenticateRequestAsync(Context, SchemeName, Context.RequestAborted);
        }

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

        byte[] providedSig;
        byte[] payloadBytes;
        try
        {
            payloadBytes = Base64UrlDecode(parts[0]);
            providedSig = Base64UrlDecode(parts[1]);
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

        SharedUser? actorUser;
        SharedUser? targetUser = null;

        if (payload.ImpersonatingUserId.HasValue && payload.ImpersonatingUserId.Value != payload.UserId)
        {
            var users = await db.Users.AsNoTracking()
                .Where(u => (u.Id == payload.UserId || u.Id == payload.ImpersonatingUserId.Value)
                            && u.IsActive
                            && u.ArchivedAt == null)
                .ToListAsync(Context.RequestAborted);
            actorUser = users.FirstOrDefault(u => u.Id == payload.UserId);
            targetUser = users.FirstOrDefault(u => u.Id == payload.ImpersonatingUserId.Value);
        }
        else
        {
            actorUser = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(
                    u => u.Id == payload.UserId && u.IsActive && u.ArchivedAt == null,
                    Context.RequestAborted);
        }

        if (actorUser is null)
        {
            return AuthenticateResult.NoResult();
        }

        var actorRole = Roles.All.FirstOrDefault(
                            r => string.Equals(r, actorUser.AppRole, StringComparison.OrdinalIgnoreCase))
                        ?? Roles.ReadOnly;

        var effectiveUser = actorUser;
        var claims = new List<Claim>
        {
            new(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeUserSession),
        };
        // Admin-to-Admin impersonation is never honoured (issue #13): the session falls back to the real Admin.
        var targetIsAdmin = targetUser is not null &&
                            string.Equals(targetUser.AppRole, Roles.Admin, StringComparison.OrdinalIgnoreCase);
        if (targetUser is not null && actorRole == Roles.Admin && !targetIsAdmin)
        {
            effectiveUser = targetUser;
            var targetRole = Roles.All.FirstOrDefault(
                                 r => string.Equals(r, targetUser.AppRole, StringComparison.OrdinalIgnoreCase))
                             ?? Roles.ReadOnly;

            claims.Add(new Claim(ClaimTypes.NameIdentifier, targetUser.Id.ToString()));
            claims.Add(new Claim(ClaimTypes.Name, targetUser.FullName));
            claims.Add(new Claim(ClaimTypes.Email, targetUser.Email));
            claims.Add(new Claim(ClaimTypes.Role, targetRole));
            claims.Add(new Claim("app_role", targetRole));
            claims.Add(new Claim("remember_me", payload.RememberMe ? "true" : "false"));
            claims.Add(new Claim(ImpersonatedByUserIdClaim, actorUser.Id.ToString()));
            claims.Add(new Claim(ImpersonatedByEmailClaim, actorUser.Email));
            claims.Add(new Claim(ImpersonatedByNameClaim, actorUser.FullName));
            claims.Add(new Claim(ImpersonatedByRoleClaim, actorRole));
            if (payload.ImpersonationSessionId.HasValue)
            {
                claims.Add(new Claim(ImpersonationSessionIdClaim, payload.ImpersonationSessionId.Value.ToString()));
            }
        }

        if (claims.Count == 1)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, actorUser.Id.ToString()));
            claims.Add(new Claim(ClaimTypes.Name, actorUser.FullName));
            claims.Add(new Claim(ClaimTypes.Email, actorUser.Email));
            claims.Add(new Claim(ClaimTypes.Role, actorRole));
            claims.Add(new Claim("app_role", actorRole));
            claims.Add(new Claim("remember_me", payload.RememberMe ? "true" : "false"));
        }

        // Issue #12: read on every request, so changing the password lifts the block at once without a new cookie.
        // It is the real person's credential that counts, also while an Admin is viewing as somebody else.
        var mustChangePassword = await db.LocalCredentials.AsNoTracking()
            .Where(c => c.UserId == actorUser.Id)
            .Select(c => c.MustChangePassword)
            .FirstOrDefaultAsync(Context.RequestAborted);
        if (mustChangePassword)
        {
            claims.Add(new Claim(MustChangePasswordClaim, "true"));
        }

        Context.Items[AuthenticatedUserItemKey] = effectiveUser;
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

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }

        return Convert.FromBase64String(s);
    }
}
