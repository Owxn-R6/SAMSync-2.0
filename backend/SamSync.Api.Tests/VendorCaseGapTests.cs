using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// ServiceNow details only come from the ServiceNow sync, and a synced case's source decides "Is Vendor Case"
/// (CaseRules): a typed ServiceNow ID is ignored, and a case from or linked to ServiceNow can't be ticked as a vendor case.
/// </summary>
public sealed class VendorCaseGapTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static async Task<(SamSyncDbContext Db, PostgresSamSyncRepository Repo)> RepoWithServiceNowWriteBack()
    {
        var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"vendor-gaps-{Guid.NewGuid():N}").Options);
        var sn = Guid.NewGuid();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = sn, PlatformType = "ServiceNow", ConnectionName = "SN", BaseUrl = "https://example.service-now.com",
            AuthMode = "OAuthClientCredentials", IsEnabled = true,
        });
        db.ConnectionDatasets.Add(new SharedConnectionDataset { Id = Guid.NewGuid(), ConnectionId = sn, DatasetKey = "cases", Direction = "Bidirectional", IsEnabled = true });
        await db.SaveChangesAsync();
        return (db, new PostgresSamSyncRepository(db, new StubMessageBus(), new PostgresOutboundSyncDispatcher(db)));
    }

    [Fact]
    public async Task A_typed_ServiceNow_ID_is_ignored_on_create_and_update()
    {
        var (db, repo) = await RepoWithServiceNowWriteBack();
        await using var _ = db;

        var created = await repo.CreateCaseAsync(new SupportCase
        {
            ShortDescription = "Agents stopped reporting", State = "Open", IsActive = true, ServiceNowId = "typed-by-hand",
        }, "support@softcat.com");
        await repo.UpdateCaseAsync(created.Id, new SupportCase
        {
            ShortDescription = "Agents stopped reporting", State = "Open", IsActive = true, ServiceNowId = "typed-again",
        }, "support@softcat.com");

        var entity = await db.Cases.SingleAsync();
        Assert.Null(entity.ServicenowCaseId);
        Assert.Equal("Internal", entity.CaseSource);
        Assert.Equal(string.Empty, created.ServiceNowId);
        // Not a vendor case, so it still goes to ServiceNow, which sends the ID back
        Assert.All(await db.OutboundSyncJobs.ToListAsync(), j => Assert.Equal("Create", j.Operation));
    }

    [Fact]
    public async Task A_case_from_ServiceNow_cannot_be_ticked_as_a_vendor_case()
    {
        var (db, repo) = await RepoWithServiceNowWriteBack();
        await using var _ = db;
        var id = Guid.NewGuid();
        db.Cases.Add(new SharedCase { Id = id, CaseSource = "ServiceNow", ServicenowCaseId = "sys-1", CaseNumber = "CS0001", State = "Open" });
        await db.SaveChangesAsync();

        var saved = await repo.UpdateCaseAsync(id.ToString(), new SupportCase
        {
            CaseNumber = "CS0001", State = "Open", IsActive = true, IsVendorCase = true, ServiceNowId = "sys-other",
        }, "support@softcat.com");

        var entity = await db.Cases.SingleAsync();
        Assert.False(entity.IsVendorCase);
        Assert.Equal("sys-1", entity.ServicenowCaseId);
        Assert.False(saved!.IsVendorCase);
        Assert.Equal("sys-1", saved.ServiceNowId);
    }

    [Fact]
    public async Task A_resolved_or_closed_case_is_saved_inactive_whatever_the_request_says()
    {
        var (db, repo) = await RepoWithServiceNowWriteBack();
        await using var _ = db;

        var created = await repo.CreateCaseAsync(new SupportCase { ShortDescription = "x", State = "Closed", IsActive = true }, "support@softcat.com");
        Assert.False(created.IsActive);
        Assert.False((await db.Cases.SingleAsync()).IsActive);

        var reopened = await repo.UpdateCaseAsync(created.Id, new SupportCase { ShortDescription = "x", State = "Open", IsActive = true }, "support@softcat.com");
        Assert.True(reopened!.IsActive);

        var resolved = await repo.UpdateCaseAsync(created.Id, new SupportCase { ShortDescription = "x", State = "Resolved", IsActive = true }, "support@softcat.com");
        Assert.False(resolved!.IsActive);
        Assert.False((await db.Cases.SingleAsync()).IsActive);
    }

    [Fact]
    public async Task A_case_raised_in_SAMSync_can_be_ticked_and_unticked()
    {
        var (db, repo) = await RepoWithServiceNowWriteBack();
        await using var _ = db;
        var created = await repo.CreateCaseAsync(new SupportCase { ShortDescription = "x", State = "Open", IsActive = true }, "support@softcat.com");
        db.OutboundSyncJobs.RemoveRange(db.OutboundSyncJobs);
        await db.SaveChangesAsync();

        await repo.UpdateCaseAsync(created.Id, new SupportCase { ShortDescription = "x", State = "Open", IsActive = true, IsVendorCase = true }, "support@softcat.com");
        Assert.True((await db.Cases.SingleAsync()).IsVendorCase);
        Assert.Equal(0, await db.OutboundSyncJobs.CountAsync());

        await repo.UpdateCaseAsync(created.Id, new SupportCase { ShortDescription = "x", State = "Open", IsActive = true, IsVendorCase = false }, "support@softcat.com");
        Assert.False((await db.Cases.SingleAsync()).IsVendorCase);
    }

    [Fact]
    public async Task The_API_keeps_ServiceNow_details_and_the_source_whatever_the_request_says()
    {
        var app = factory.WithWebHostBuilder(_ => { });
        await using var __ = app;
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Support");

        // The sample ServiceNow case: ticking it as a vendor case or changing its ServiceNow details is ignored
        var put = await client.PutAsJsonAsync("/api/cases/cas-001", new
        {
            caseNumber = "CS0482910", serviceNowId = "changed", accountName = "Northbridge Financial Group", isActive = true,
            priority = "P2", state = "Open", assignedUserId = "usr-003", shortDescription = "x", openedAt = "2026-12-01",
            isVendorCase = true, caseSource = "Flexera", updatedOnSn = "1999-01-01 00:00",
        });
        put.EnsureSuccessStatusCode();
        var body = (await put.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("sn-case-8812", (string?)body["serviceNowId"]);
        Assert.Equal("ServiceNow", (string?)body["caseSource"]);
        Assert.Equal("2026-12-02 08:40", (string?)body["updatedOnSn"]);
        Assert.False((bool?)body["isVendorCase"]);

        // A new case takes no ServiceNow ID or source from the request
        var post = await client.PostAsJsonAsync("/api/cases", new
        {
            accountName = "Northbridge Financial Group", isActive = true, priority = "P3", state = "Open",
            shortDescription = "Raised with Flexera", isVendorCase = true, serviceNowId = "typed", caseSource = "ServiceNow",
        });
        post.EnsureSuccessStatusCode();
        var made = (await post.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool?)made["isVendorCase"]);
        Assert.Equal(string.Empty, (string?)made["serviceNowId"]);
        Assert.Equal("Internal", (string?)made["caseSource"]);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
