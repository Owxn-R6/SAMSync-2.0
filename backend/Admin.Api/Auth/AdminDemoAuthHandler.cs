using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Admin.Api.Auth;

/// <summary>
/// Registered only when ConnectionStrings:Default is empty (local demo / test mode).
/// Defaults to the seeded Admin user (Owen Harrison) and honours X-Demo-Role for RBAC testing.
/// </summary>
public sealed class AdminDemoAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DemoAuth";
    public static readonly Guid DemoAdminId = Guid.Parse("10000000-0000-0000-0000-000000000001");

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var requestedRole = Request.Headers["X-Demo-Role"].FirstOrDefault()?.Trim();
        var role = AdminPolicies.AllRoles.FirstOrDefault(
                       r => string.Equals(r, requestedRole, StringComparison.OrdinalIgnoreCase))
                   ?? "Admin";

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, DemoAdminId.ToString()),
            new(ClaimTypes.Name, "Owen Harrison"),
            new(ClaimTypes.Email, "OwenHa@softcat.com"),
            new(ClaimTypes.Role, role),
            new("app_role", role),
        };

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
