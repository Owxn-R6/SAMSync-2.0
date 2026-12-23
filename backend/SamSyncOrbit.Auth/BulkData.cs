namespace SamSyncOrbit.Auth;
/// Issue #403: bulk import (Admin console) and mass update (SAMSync lists). Admins only for now; CJT and others don't get it. People only, no API client scope.
public static class BulkData
{
    public const string Policy = "BulkData";
    public static readonly string[] GrantedRoles = [Roles.Admin];
    public static bool IsGranted(System.Security.Claims.ClaimsPrincipal user) => GrantedRoles.Any(user.IsInRole);
}
