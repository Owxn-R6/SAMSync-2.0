using Microsoft.AspNetCore.Authorization;

namespace Admin.Api.Auth;

public static class AdminPolicies
{
    public const string AdminOnly = "AdminOnly";

    public static readonly string[] AllRoles = Roles.All;

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(AdminOnly, policy => policy.RequireRole(Roles.Admin));
        options.AddPolicy(BulkData.Policy, policy => policy.RequireAssertion(ctx => BulkData.IsGranted(ctx.User)));
    }
}
