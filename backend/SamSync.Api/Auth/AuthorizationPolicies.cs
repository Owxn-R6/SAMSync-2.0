using Microsoft.AspNetCore.Authorization;

namespace SamSync.Api.Auth;

public static class AuthorizationPolicies
{
    public const string AnyAuthenticated = "AnyAuthenticated";
    public const string AccountsWrite = "AccountsWrite";
    public const string ConsultancyWrite = "ConsultancyWrite";
    public const string DocumentsWrite = "DocumentsWrite";
    public const string CasesWrite = "CasesWrite";
    public const string MappingsWrite = "MappingsWrite";
    public const string BugsWrite = "BugsWrite";
    public const string UsersManage = "UsersManage";
    public const string AutomationManage = "AutomationManage";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(AnyAuthenticated, p => p.RequireRole(Roles.All));
        options.AddPolicy(AccountsWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support));
        options.AddPolicy(ConsultancyWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt));
        options.AddPolicy(DocumentsWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Consultant));
        options.AddPolicy(CasesWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Support));
        options.AddPolicy(MappingsWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Support));
        options.AddPolicy(BugsWrite, p => p.RequireRole(Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support));
        options.AddPolicy(UsersManage, p => p.RequireRole(Roles.Admin));
        options.AddPolicy(AutomationManage, p => p.RequireRole(Roles.Admin, Roles.Lead));
    }
}
