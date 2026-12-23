using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SamSyncOrbit.SharedData;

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
    public const string MustChangePasswordClaim = SessionCookie.MustChangePasswordClaim;
    public const string CookieName = SessionCookie.CookieName;

    public static void IssueSessionCookie(
        HttpContext httpContext,
        IConfiguration config,
        Guid userId,
        string email,
        bool rememberMe = false,
        int sessionVersion = 0) =>
        SessionCookie.Issue(httpContext, config, userId, email, rememberMe, sessionVersion: sessionVersion);

    public static void ClearSessionCookie(HttpContext httpContext) => SessionCookie.Clear(httpContext);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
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
        var db = scope.ServiceProvider.GetService<PlatformDbContext>();
        if (db is null)
        {
            return AuthenticateResult.NoResult();
        }

        var actorUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(
                u => u.Id == payload.UserId && u.IsActive && u.ArchivedAt == null,
                Context.RequestAborted);

        var (valid, mustChangePassword) = await SessionCookie.CheckActorAsync(db, actorUser, payload, Context.RequestAborted);
        if (!valid || actorUser is null)
        {
            return AuthenticateResult.NoResult();
        }

        var actorRole = Roles.All.FirstOrDefault(
                            r => string.Equals(r, actorUser.AppRole, StringComparison.OrdinalIgnoreCase))
                        ?? Roles.ReadOnly;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, actorUser.Id.ToString()),
            new(ClaimTypes.Name, actorUser.FullName),
            new(ClaimTypes.Email, actorUser.Email),
            new(ClaimTypes.Role, actorRole),
            new("app_role", actorRole),
            new("remember_me", payload.RememberMe ? "true" : "false"),
        };

        if (mustChangePassword)
        {
            claims.Add(new Claim(MustChangePasswordClaim, "true"));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }
}
