using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Orbit.Api.Auth;

/// <summary>
/// Local demo mode only (no ConnectionStrings:Default): everyone is a demo user, like SamSync.Api's DevAuthHandler.
/// The role is X-Dev-Role if sent, else ORBIT_DEMO_ROLE (default Admin), so every ORBIT screen can be tried.
/// Never registered when a database is configured.
/// </summary>
public sealed class DemoAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "OrbitDemoAuth";
    public static readonly Guid DemoUserId = new("00000000-0000-0000-0000-0000000000d0");

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var requested = Request.Headers["X-Dev-Role"].FirstOrDefault() ?? configuration["ORBIT_DEMO_ROLE"] ?? Roles.Admin;
        var role = Roles.All.FirstOrDefault(r => r.Equals(requested, StringComparison.OrdinalIgnoreCase)) ?? Roles.ReadOnly;

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, DemoUserId.ToString()),
            new Claim(ClaimTypes.Name, "Demo user"),
            new Claim(ClaimTypes.Email, "demo.user@example.com"),
            new Claim(ClaimTypes.Role, role),
            new Claim("app_role", role),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
