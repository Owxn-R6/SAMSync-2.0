using Microsoft.AspNetCore.Authorization;

namespace SamSync.Api.Auth;

public static class AuthorizationPolicies
{
    public const string AnyAuthenticated = "AnyAuthenticated";

    public const string AccountsRead = "AccountsRead";
    public const string AccountsWrite = "AccountsWrite";
    public const string AccountsDelete = "AccountsDelete";
    /// <summary>Retire an account when the customer leaves, or reinstate it. The account's data is kept.</summary>
    public const string AccountsRetire = "AccountsRetire";
    /// <summary>Add or remove names on the account people lists (Intelligence Analyst, ITXM Specialist).</summary>
    public const string AccountListsManage = "AccountListsManage";
    /// <summary>Delete an activity on an account. AccountsWrite without CJT, who never delete.</summary>
    public const string ActivitiesDelete = "ActivitiesDelete";

    public const string RenewalsRead = "RenewalsRead";
    public const string RenewalsWrite = "RenewalsWrite";
    public const string RenewalsDelete = "RenewalsDelete";

    public const string ConsultancyRead = "ConsultancyRead";
    public const string ConsultancyWrite = "ConsultancyWrite";
    public const string ConsultancyDelete = "ConsultancyDelete";

    public const string TasksRead = "TasksRead";
    public const string TasksWrite = "TasksWrite";
    public const string TasksDelete = "TasksDelete";
    /// <summary>Issue #552: remove a time entry (one's own; anyone's for Admin and Lead, checked in the controller). TasksWrite without CJT, who never delete.</summary>
    public const string TimeEntriesDelete = "TimeEntriesDelete";
    /// <summary>Issue #552: set or remove an account's contracted hours. Admin and Lead, people only.</summary>
    public const string ContractHoursManage = "ContractHoursManage";

    public const string DocumentsRead = "DocumentsRead";
    public const string DocumentsWrite = "DocumentsWrite";
    public const string DocumentsDelete = "DocumentsDelete";

    public const string ServersRead = "ServersRead";
    public const string ServersWrite = "ServersWrite";
    /// <summary>Delete a wrongly set up server. Admins only, never an API client.</summary>
    public const string ServersDelete = "ServersDelete";
    /// <summary>A server monitor's report. servers:heartbeat allows only this; servers:write still does it too.</summary>
    public const string ServersHeartbeat = "ServersHeartbeat";

    public const string CasesRead = "CasesRead";
    public const string CasesWrite = "CasesWrite";
    public const string CasesDelete = "CasesDelete";
    /// <summary>Issue #654: raise a case from a consultancy project (owner decision, 28 Dec).</summary>
    public const string ProjectCasesCreate = "ProjectCasesCreate";
    /// <summary>Issue #484: unlink a vendor case from a customer case. CasesWrite without CJT, who never delete.</summary>
    public const string CaseLinksDelete = "CaseLinksDelete";

    public const string MappingsRead = "MappingsRead";
    public const string MappingsWrite = "MappingsWrite";
    public const string MappingsDelete = "MappingsDelete";


    public const string PagesRead = "PagesRead";
    public const string PagesWrite = "PagesWrite";

    public const string CustomReportsRead = "CustomReportsRead";
    public const string CustomReportsWrite = "CustomReportsWrite";
    public const string CustomReportsDelete = "CustomReportsDelete";

    public const string NotesRead = "NotesRead";
    public const string NotesWrite = "NotesWrite";
    public const string NotesDelete = "NotesDelete";

    public const string CalendarRead = "CalendarRead";
    public const string CalendarWrite = "CalendarWrite";
    public const string CalendarManage = "CalendarManage";
    /// <summary>Delete a calendar event. CalendarWrite without CJT, who never delete.</summary>
    public const string CalendarDelete = "CalendarDelete";

    public const string UsersManage = "UsersManage";
    /// <summary>Issue #403: change many records at once from a list page. Admins only, never API clients.</summary>
    public const string BulkData = SamSyncOrbit.Auth.BulkData.Policy;
    public const string DataQualityRead = "DataQualityRead";
    /// <summary>Raw connector records (GET /api/connector-data): every field a source sent, before any role or finance rule. Admins only, people only.</summary>
    public const string ConnectorDataRead = "ConnectorDataRead";
    public const string EscalationsRead = "EscalationsRead";
    /// <summary>The quarterly management report, money included (owner decision, 31 Dec). People only.</summary>
    public const string QuarterlyRead = "QuarterlyRead";
    public const string AutomationManage = "AutomationManage";
    public const string NotificationsSend = "NotificationsSend";
    /// <summary>Issue #138: build and copy a customer mailing list. Admins only, never API clients.</summary>
    public const string MailingListsExport = "MailingListsExport";
    /// <summary>Issue #138: record that a contact asked to be taken off mailing lists. Anyone who edits contacts (CJT too: it's not a delete), people only.</summary>
    public const string ContactsOptOut = "ContactsOptOut";
    /// <summary>Issue #138: remove a staff opt-out recorded by mistake. Admins only, people only.</summary>
    public const string ContactsOptOutRemove = "ContactsOptOutRemove";
    /// <summary>Issue #580: export and anonymise people's data, and the legal hold. Admins only, never an API client.</summary>
    public const string PersonalDataManage = "PersonalDataManage";

    public const string ReleasesRead = "ReleasesRead";
    public const string ReleasesWrite = "ReleasesWrite";

    private static void RequireRoleOrScope(
        AuthorizationOptions options,
        string policyName,
        string[] humanRoles,
        params string[] apiScopes)
    {
        options.AddPolicy(policyName, p => p.RequireAssertion(ctx =>
        {
            var isApiClient = ctx.User.HasClaim(
                ApiClientAuthService.AuthTypeClaim,
                ApiClientAuthService.AuthTypeApiClient);
            if (isApiClient)
            {
                return apiScopes.Any(s => ctx.User.HasClaim(ApiClientAuthService.ScopeClaim, s));
            }

            return humanRoles.Any(r => ctx.User.IsInRole(r));
        }));
    }

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(AnyAuthenticated, p => p.RequireAssertion(ctx =>
        {
            var isApiClient = ctx.User.HasClaim(
                ApiClientAuthService.AuthTypeClaim,
                ApiClientAuthService.AuthTypeApiClient);
            return !isApiClient && Roles.All.Any(r => ctx.User.IsInRole(r));
        }));

        options.AddPolicy(UsersManage, p => p.RequireAssertion(ctx =>
        {
            var isApiClient = ctx.User.HasClaim(
                ApiClientAuthService.AuthTypeClaim,
                ApiClientAuthService.AuthTypeApiClient);
            return !isApiClient && ctx.User.IsInRole(Roles.Admin);
        }));

        options.AddPolicy(MailingListsExport, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && ctx.User.IsInRole(Roles.Admin)));

        options.AddPolicy(ContactsOptOut, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && new[] { Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt }.Any(ctx.User.IsInRole)));

        options.AddPolicy(ContactsOptOutRemove, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && ctx.User.IsInRole(Roles.Admin)));

        options.AddPolicy(PersonalDataManage, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && ctx.User.IsInRole(Roles.Admin)));

        options.AddPolicy(BulkData, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && SamSyncOrbit.Auth.BulkData.IsGranted(ctx.User)));

        options.AddPolicy(ConnectorDataRead, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && ctx.User.IsInRole(Roles.Admin)));

        // Issue #177: people only, no API clients.
        options.AddPolicy(DataQualityRead, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && (ctx.User.IsInRole(Roles.Admin) || ctx.User.IsInRole(Roles.Lead))));

        // Issue #150: the Lead view. People only.
        options.AddPolicy(EscalationsRead, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && (ctx.User.IsInRole(Roles.Admin) || ctx.User.IsInRole(Roles.Lead))));

        options.AddPolicy(QuarterlyRead, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && (ctx.User.IsInRole(Roles.Admin) || ctx.User.IsInRole(Roles.Lead) || ctx.User.IsInRole(Roles.Cjt))));

        // CJT (Customer Journey) manage the whole customer journey: they create, update and retire everything, but never
        // delete or reach anything admin-only (owner decision, 23 Dec). Retiring is soft (SetAccountRetiredAsync keeps the data). ORBIT follows the same rule (OrbitStore.SaveEntry).
        RequireRoleOrScope(options, AccountsRead, Roles.All, "accounts:read");
        RequireRoleOrScope(options, AccountsWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt], "accounts:write");
        // Deleting an account removes it from both apps, so only Admins. Retiring keeps everything for reporting.
        RequireRoleOrScope(options, AccountsDelete, [Roles.Admin], "accounts:delete");
        RequireRoleOrScope(options, AccountsRetire, [Roles.Admin, Roles.Lead, Roles.Cjt], "accounts:retire");
        RequireRoleOrScope(options, AccountListsManage, [Roles.Admin, Roles.Lead], "accounts:lists");
        RequireRoleOrScope(options, ActivitiesDelete, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support], "accounts:write");

        RequireRoleOrScope(options, RenewalsRead, Roles.All, "renewals:read");
        RequireRoleOrScope(options, RenewalsWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt], "renewals:write");
        RequireRoleOrScope(options, RenewalsDelete, [Roles.Admin, Roles.Lead], "renewals:delete");

        RequireRoleOrScope(options, ConsultancyRead, Roles.All, "consultancy:read");
        RequireRoleOrScope(options, ConsultancyWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt], "consultancy:write");
        RequireRoleOrScope(options, ConsultancyDelete, [Roles.Admin, Roles.Lead], "consultancy:delete");

        RequireRoleOrScope(options, TasksRead, Roles.All, "tasks:read");
        RequireRoleOrScope(options, TasksWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt], "tasks:write");
        RequireRoleOrScope(options, TasksDelete, [Roles.Admin, Roles.Lead], "tasks:delete");
        RequireRoleOrScope(options, TimeEntriesDelete, [Roles.Admin, Roles.Lead, Roles.Consultant], "tasks:write");
        options.AddPolicy(ContractHoursManage, p => p.RequireAssertion(ctx =>
            !ctx.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient)
            && (ctx.User.IsInRole(Roles.Admin) || ctx.User.IsInRole(Roles.Lead))));

        RequireRoleOrScope(options, DocumentsRead, Roles.All, "documents:read");
        RequireRoleOrScope(options, DocumentsWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt], "documents:write");
        RequireRoleOrScope(options, DocumentsDelete, [Roles.Admin, Roles.Lead], "documents:delete");

        RequireRoleOrScope(options, ServersRead, Roles.All, "servers:read");
        // Servers are edited from a document's Servers tab, so the same roles as DocumentsWrite.
        RequireRoleOrScope(options, ServersWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt], "servers:write");
        RequireRoleOrScope(options, ServersDelete, [Roles.Admin]);
        RequireRoleOrScope(options, ServersHeartbeat, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt], "servers:heartbeat", "servers:write");

        RequireRoleOrScope(options, CasesRead, Roles.All, "cases:read");
        RequireRoleOrScope(options, ProjectCasesCreate, [Roles.Admin, Roles.Lead, Roles.Consultant], "cases:write");
        RequireRoleOrScope(options, CasesWrite, [Roles.Admin, Roles.Lead, Roles.Support, Roles.Cjt], "cases:write");
        RequireRoleOrScope(options, CasesDelete, [Roles.Admin, Roles.Lead], "cases:delete");
        RequireRoleOrScope(options, CaseLinksDelete, [Roles.Admin, Roles.Lead, Roles.Support], "cases:write");

        RequireRoleOrScope(options, MappingsRead, Roles.All, "mappings:read");
        RequireRoleOrScope(options, MappingsWrite, [Roles.Admin, Roles.Lead, Roles.Support, Roles.Cjt], "mappings:write");
        RequireRoleOrScope(options, MappingsDelete, [Roles.Admin, Roles.Lead], "mappings:delete");


        RequireRoleOrScope(options, PagesRead, Roles.All, "pages:read");
        RequireRoleOrScope(options, PagesWrite, [Roles.Admin, Roles.Lead], "pages:write");

        RequireRoleOrScope(options, CustomReportsRead, Roles.All, "reporting:read");
        RequireRoleOrScope(options, CustomReportsWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt], "reporting:write");
        RequireRoleOrScope(options, CustomReportsDelete, [.. Roles.All.Except([Roles.Cjt, Roles.ReadOnly])], "reporting:delete");

        RequireRoleOrScope(options, NotesRead, Roles.All, "notes:read");
        RequireRoleOrScope(options, NotesWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt], "notes:write");
        // Which note can be deleted (own, or any for Admin and Lead) is checked in the repository.
        RequireRoleOrScope(options, NotesDelete, [.. Roles.All.Except([Roles.Cjt])], "notes:delete");

        RequireRoleOrScope(options, CalendarRead, Roles.All, "calendar:read");
        RequireRoleOrScope(options, CalendarWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt], "calendar:write");
        RequireRoleOrScope(options, CalendarManage, [Roles.Admin, Roles.Lead], "calendar:manage");
        RequireRoleOrScope(options, CalendarDelete, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support], "calendar:write");

        RequireRoleOrScope(options, AutomationManage, [Roles.Admin, Roles.Lead], "automation:write");
        RequireRoleOrScope(options, NotificationsSend, [Roles.Admin], "notifications:write");

        // Vendor product versions (Home page). Anyone signed in reads them; the roles that work with customers' estates
        // can sync a page from docs.flexera.com.
        RequireRoleOrScope(options, ReleasesRead, Roles.All, "releases:read");
        RequireRoleOrScope(options, ReleasesWrite, [Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Support, Roles.Cjt], "releases:write");
    }
}
