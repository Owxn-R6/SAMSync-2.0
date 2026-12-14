using Microsoft.AspNetCore.Authorization;

namespace Admin.Api.Auth;

public static class AdminPolicies
{
    public const string AdminOnly = "AdminOnly";

    public static readonly string[] AllRoles = ["Admin", "Lead", "Consultant", "Support", "CJT", "ReadOnly"];

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(AdminOnly, policy => policy.RequireRole("Admin"));
    }
}
