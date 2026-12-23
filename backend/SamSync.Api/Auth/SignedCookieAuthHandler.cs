using System.Security.Claims;
using System.Text.Encodings.Web;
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
    public const string CookieName = SessionCookie.CookieName;
    public const string AuthenticatedUserItemKey = "SamSync.AuthenticatedUser";
    public const string ImpersonatedByUserIdClaim = "impersonated_by_user_id";
    public const string ImpersonatedByEmailClaim = "impersonated_by_email";
    public const string ImpersonatedByNameClaim = "impersonated_by_name";
    public const string ImpersonatedByRoleClaim = "impersonated_by_role";
    public const string ImpersonationSessionIdClaim = "impersonation_session_id";
    public const string MustChangePasswordClaim = SessionCookie.MustChangePasswordClaim;

    public static void IssueSessionCookie(
        HttpContext httpContext,
        IConfiguration config,
        Guid userId,
        string email,
        bool rememberMe = false,
        Guid? impersonatingUserId = null,
        Guid? impersonationSessionId = null,
        int sessionVersion = 0) =>
        SessionCookie.Issue(httpContext, config, userId, email, rememberMe, impersonatingUserId, impersonationSessionId, sessionVersion);

    public static void ClearSessionCookie(HttpContext httpContext) => SessionCookie.Clear(httpContext);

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

        SessionTokenPayload? payload;
        try
        {
            payload = SessionCookie.Read(token, configuration);
        }
        catch (InvalidOperationException ex)
        {
            Logger.LogWarning(ex, "Session validation skipped because AUTH_SIGNING_KEY is not properly configured.");
            return AuthenticateResult.NoResult();
        }

        if (payload is null)
        {
            return AuthenticateResult.NoResult();
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetLivePlatformDb();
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

        // The real person's session and credential count, also while an Admin is viewing as somebody else.
        var (valid, mustChangePassword) = await SessionCookie.CheckActorAsync(db, actorUser, payload, Context.RequestAborted);
        if (!valid || actorUser is null)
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

        if (mustChangePassword)
        {
            claims.Add(new Claim(MustChangePasswordClaim, "true"));
        }

        Context.Items[AuthenticatedUserItemKey] = effectiveUser;
        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }
}
