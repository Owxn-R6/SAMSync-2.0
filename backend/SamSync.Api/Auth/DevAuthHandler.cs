using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace SamSync.Api.Auth;

/// <summary>
/// Development-only header authentication handler so the React role switcher
/// can exercise real server-side [Authorize(Policy = ...)] checks before
/// Microsoft Entra ID OIDC is wired up.
/// </summary>
public sealed class DevAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "DevHeaderAuth";

    public DevAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var requestedRole = Request.Headers["X-Dev-Role"].FirstOrDefault();
        var role = Roles.All.Contains(requestedRole, StringComparer.OrdinalIgnoreCase)
            ? Roles.All.First(r => r.Equals(requestedRole, StringComparison.OrdinalIgnoreCase))
            : Roles.ReadOnly;

        var email = Request.Headers["X-Dev-User"].FirstOrDefault() ?? $"{role.ToLowerInvariant()}@softcat.com";

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, email),
            new Claim(ClaimTypes.Name, email),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Role, role),
        };

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
