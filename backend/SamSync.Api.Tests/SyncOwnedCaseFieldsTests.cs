using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #693: state and assignee a sync would write over can't be changed, on the case save or in bulk.</summary>
public sealed class SyncOwnedCaseFieldsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static SupportCase Case(string source, string serviceNowId = "") =>
        new() { CaseSource = source, ServiceNowId = serviceNowId, State = "Open", IsActive = true, AssignedUserId = "usr-001" };

    [Theory]
    [InlineData("ServiceNow", "", true, true)]
    [InlineData("Internal", "sys-1", true, true)] // raised in Sync, since linked to ServiceNow
    [InlineData("Flexera", "", true, false)]
    [InlineData("Internal", "", false, false)]
    public void Only_the_fields_the_source_owns_are_refused(string source, string serviceNowId, bool stateOwned, bool assigneeOwned)
    {
        var existing = Case(source, serviceNowId);
        string? Refused(Action<SupportCase> change)
        {
            var updated = Case(source, serviceNowId);
            change(updated);
            return CaseRules.SyncOwnedChange(existing, updated);
        }

        Assert.Null(Refused(_ => { }));
        Assert.Null(Refused(u => u.State = " "));
        Assert.Equal(stateOwned, Refused(u => u.State = "Closed") is not null);
        Assert.Equal(stateOwned, Refused(u => u.IsActive = false) is not null);
        Assert.Equal(assigneeOwned, Refused(u => u.AssignedUserId = "usr-002") is not null);
        Assert.Equal(assigneeOwned, Refused(u => u.AssignedUserId = null) is not null);
    }

    [Fact]
    public void A_stale_value_the_user_did_not_change_keeps_the_stored_one()
    {
        var existing = Case("ServiceNow");
        (existing.State, existing.IsActive, existing.AssignedUserId) = ("Resolved", false, "usr-002");
        // The page loaded Open / usr-001, before the sync moved both on
        var updated = Case("ServiceNow");
        updated.Loaded = new("Open", true, "usr-001");

        Assert.Null(CaseRules.SyncOwnedChange(existing, updated));
        Assert.Equal(("Resolved", false, "usr-002"), (updated.State, updated.IsActive, updated.AssignedUserId));

        var changed = Case("ServiceNow");
        changed.Loaded = new("Open", true, "usr-001");
        changed.State = "Closed";
        Assert.NotNull(CaseRules.SyncOwnedChange(existing, changed));
        (changed.State, changed.AssignedUserId) = ("Open", "usr-003");
        Assert.NotNull(CaseRules.SyncOwnedChange(existing, changed));
    }

    [Fact]
    public async Task Over_http_a_direct_save_or_bulk_update_gets_400_and_nothing_changes()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = app.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        admin.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Admin);
        async Task<SupportCase> Read() => (await admin.GetFromJsonAsync<List<SupportCase>>("/api/cases"))!.Single(c => c.Id == "cas-001");

        var before = await Read();
        var edit = await Read();
        edit.State = "Resolved";
        var put = await admin.PutAsJsonAsync("/api/cases/cas-001", edit);
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        Assert.Contains("managed in ServiceNow", await put.Content.ReadAsStringAsync());

        var bulk = await admin.PostAsJsonAsync("/api/bulk-update",
            new { recordType = "cases", ids = new[] { "cas-001" }, changes = new { assignedUserId = "usr-002", priority = "P4" } });
        Assert.Equal(HttpStatusCode.BadRequest, bulk.StatusCode);
        Assert.Contains("managed in ServiceNow", await bulk.Content.ReadAsStringAsync());

        var after = await Read();
        Assert.Equal((before.State, before.AssignedUserId, before.Priority), (after.State, after.AssignedUserId, after.Priority));

        // Its other fields still save, also from a page that loaded an older state.
        after.State = "Waiting";
        after.Loaded = new("Waiting", after.IsActive, after.AssignedUserId);
        after.Priority = "P4";
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/cases/cas-001", after)).StatusCode);
    }
}
