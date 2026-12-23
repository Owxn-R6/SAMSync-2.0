using System.Security.Claims;

namespace SamSyncOrbit.Auth;

/// <summary>
/// Issue #403: the "Bulk data" permission for the Admin console import and the SAMSync mass update. Admins only for now;
/// CJT and the other roles don't get it. People only: no API client scope grants it.
/// </summary>
public static class BulkData
{
    public const string Policy = "BulkData";

    public static readonly string[] GrantedRoles = [Roles.Admin];

    public static bool IsGranted(ClaimsPrincipal user) => GrantedRoles.Any(user.IsInRole);
}
