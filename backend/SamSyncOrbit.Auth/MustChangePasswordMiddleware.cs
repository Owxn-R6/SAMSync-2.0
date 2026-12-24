using Microsoft.AspNetCore.Http;

namespace SamSyncOrbit.Auth;

/// <summary>
/// Issue #12: somebody signed in with a temporary password may only see who they are, change the password, stop
/// viewing as somebody else, or sign out. Every other API call answers 403 with <c>mustChangePassword: true</c>
/// until the password is changed, so the block holds even if the page is bypassed.
/// Runs after authentication, which sets <see cref="SessionCookie.MustChangePasswordClaim"/>.
/// One list for SAMSync and the Admin API: the Admin API has no impersonate/stop route, so that entry only 404s there.
/// KEEP IN STEP with SamSyncLogin.Who in orbit/src/Orbit.Web.
/// </summary>
public sealed class MustChangePasswordMiddleware(RequestDelegate next)
{
    public const string Code = "must_change_password";

    private static readonly string[] AllowedPaths =
    [
        "/api/health",
        "/api/auth/me",
        "/api/auth/login",
        "/api/auth/logout",
        "/api/auth/change-password",
        "/api/auth/set-password", // issue #148: a link works whoever is signed in on that browser
        "/api/auth/impersonate/stop",
    ];

    public static bool IsAllowed(PathString path) =>
        !path.StartsWithSegments("/api") ||
        AllowedPaths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase));

    public Task InvokeAsync(HttpContext context)
    {
        if (context.User.HasClaim(SessionCookie.MustChangePasswordClaim, "true") &&
            !IsAllowed(context.Request.Path))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return context.Response.WriteAsJsonAsync(new
            {
                error = "Change your temporary password before you carry on.",
                code = Code,
                mustChangePassword = true,
            });
        }

        return next(context);
    }
}
