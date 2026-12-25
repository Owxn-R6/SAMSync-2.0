using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using Xunit;
using P = SamSync.Api.Auth.AuthorizationPolicies;

namespace SamSync.Api.Tests;

/// <summary>CJT create, update and retire everything, but never delete or reach anything admin-only (owner decision, 23 Dec).</summary>
public sealed class CjtPermissionsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string[] CjtMay =
    [
        P.AccountsRead, P.AccountsWrite, P.AccountsRetire, P.RenewalsRead, P.RenewalsWrite, P.ConsultancyRead, P.ConsultancyWrite, P.TasksRead, P.TasksWrite,
        P.DocumentsRead, P.DocumentsWrite, P.ServersRead, P.ServersWrite, P.CasesRead, P.CasesWrite, P.MappingsRead, P.MappingsWrite,
        P.PagesRead, P.NotesRead, P.NotesWrite, P.CalendarRead, P.CalendarWrite, P.ReleasesRead, P.ReleasesWrite, P.AnyAuthenticated, P.ContactsOptOut,
    ];

    private static readonly string[] CjtMayNot =
    [
        P.AccountsDelete, P.ActivitiesDelete, P.RenewalsDelete, P.ConsultancyDelete, P.TasksDelete, P.DocumentsDelete,
        P.CasesDelete, P.CaseLinksDelete, P.MappingsDelete, P.NotesDelete, P.CalendarDelete,
        // Admin and Lead only
        P.UsersManage, P.BulkData, P.AccountListsManage, P.CalendarManage, P.AutomationManage, P.NotificationsSend, P.MailingListsExport, P.ContactsOptOutRemove, P.DataQualityRead, P.EscalationsRead, P.PagesWrite,
    ];

    private static ClaimsPrincipal As(string role) => new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));

    private async Task<bool> Allowed(string role, string policy)
        => (await factory.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(As(role), policy)).Succeeded;

    [Fact]
    public async Task Cjt_may_create_and_update_everything_but_never_delete_or_administer()
    {
        foreach (var policy in CjtMay) Assert.True(await Allowed(Roles.Cjt, policy), policy);
        foreach (var policy in CjtMayNot) Assert.False(await Allowed(Roles.Cjt, policy), policy);
    }

    [Fact]
    public async Task A_read_only_user_still_changes_nothing()
    {
        foreach (var policy in CjtMay.Where(p => p.EndsWith("Write")).Concat(CjtMayNot.Except([P.NotesDelete])))
            Assert.False(await Allowed(Roles.ReadOnly, policy), policy);
    }

    // Catches a DELETE added later under a policy CJT passes
    [Fact]
    public async Task Every_delete_endpoint_refuses_cjt()
    {
        var deletes = typeof(Program).Assembly.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods().Where(m => m.GetCustomAttribute<HttpDeleteAttribute>() is not null)
                .Select(m => (Name: $"{t.Name}.{m.Name}", Policy: (m.GetCustomAttribute<AuthorizeAttribute>() ?? t.GetCustomAttribute<AuthorizeAttribute>())?.Policy)))
            .ToList();
        Assert.NotEmpty(deletes);
        foreach (var (name, policy) in deletes)
        {
            Assert.NotNull(policy);
            Assert.False(await Allowed(Roles.Cjt, policy!), name);
        }
    }

    [Fact]
    public async Task Over_http_cjt_can_edit_retire_and_reinstate_an_account_but_not_delete_it()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        HttpClient Client(string role)
        {
            var c = isolated.CreateClient();
            c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
            c.DefaultRequestHeaders.Add("X-Dev-Role", role);
            return c;
        }
        var cjt = Client(Roles.Cjt);
        var account = (await cjt.GetFromJsonAsync<List<Account>>("/api/accounts"))!.Single(a => a.Id == "acc-001");
        account.AccountManager = "Jordan Blake";
        Assert.Equal(HttpStatusCode.OK, (await cjt.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        var retired = await cjt.PostAsJsonAsync("/api/accounts/acc-001/retire", new RetireAccountRequest { Reason = "Left the service" });
        Assert.Equal(HttpStatusCode.OK, retired.StatusCode);
        Assert.True((await retired.Content.ReadFromJsonAsync<Account>())!.IsRetired);
        // Soft: the account is still there to reinstate
        Assert.Contains((await cjt.GetFromJsonAsync<List<Account>>("/api/accounts"))!, a => a.Id == "acc-001" && a.IsRetired);
        Assert.Equal(HttpStatusCode.OK, (await cjt.PostAsync("/api/accounts/acc-001/reinstate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cjt.DeleteAsync("/api/accounts/acc-001")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cjt.GetAsync("/api/calendar/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(Roles.ReadOnly).PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
    }
}
