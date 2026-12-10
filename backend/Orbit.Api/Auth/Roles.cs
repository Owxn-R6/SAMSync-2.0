using Microsoft.AspNetCore.Authorization;

namespace Orbit.Api.Auth;

/// <summary>The same six roles as SAMSync (SamSync.Api/Auth/Roles.cs), so one shared.users row works in both apps.</summary>
public static class Roles
{
    public const string Admin = "Admin";
    public const string Lead = "Lead";
    public const string Consultant = "Consultant";
    public const string Support = "Support";
    public const string Cjt = "CJT";
    public const string ReadOnly = "ReadOnly";

    public static readonly string[] All = [Admin, Lead, Consultant, Support, Cjt, ReadOnly];
}

public static class OrbitPolicies
{
    public const string AnyAuthenticated = "AnyAuthenticated";

    /// <summary>Notes, mutes, plans, QBR dates, analysts, suggestions: everyone except ReadOnly.</summary>
    public const string OrbitWrite = "OrbitWrite";

    /// <summary>Connections, engagement weights, exports: Admin only (doc 02, 2.4).</summary>
    public const string OrbitAdmin = "OrbitAdmin";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(AnyAuthenticated, p => p.RequireAuthenticatedUser());
        options.AddPolicy(OrbitWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt));
        options.AddPolicy(OrbitAdmin, p => p.RequireRole(Roles.Admin));
        options.FallbackPolicy = options.GetPolicy(AnyAuthenticated);
    }
}
