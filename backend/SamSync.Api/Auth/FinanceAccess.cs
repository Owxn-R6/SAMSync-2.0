using System.Security.Claims;

namespace SamSync.Api.Auth;

/// <summary>
/// Money (consultancy revenue and gross profit, and renewal values from issue #549) is for Admin, Lead and CJT, and API clients
/// with the consultancy:finance scope. KEEP IN STEP with the site's consultancy:finance permission in frontend/src/auth/RoleProvider.tsx.
/// </summary>
public static class FinanceAccess
{
    public static bool Allowed(ClaimsPrincipal user) =>
        user.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            ? user.HasClaim(ApiClientAuthService.ScopeClaim, "consultancy:finance")
            : user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Lead) || user.IsInRole(Roles.Cjt);
}
