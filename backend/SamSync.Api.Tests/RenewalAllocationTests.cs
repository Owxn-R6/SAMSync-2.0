using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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

/// <summary>Issue #194: a renewal's products and per-product licence allocations are saved.</summary>
public sealed class RenewalAllocationTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static RenewalProductAllocation Alloc(string productId, int count) => new() { ProductId = productId, LicenseCount = count };

    private static AccountRenewal Renewal(string accountId, params string[] productIds) => new()
    {
        AccountId = accountId, BillingSchedule = "3 Years", DealLength = "1 Year",
        StartDate = "2027-01-01", EndDate = "2027-12-31", LicenseCount = 100, ApplicableProductIds = [.. productIds]
    };

    private static (string, int)[] Split(AccountRenewal r) =>
        r.ProductAllocations.Select(a => (a.ProductId, a.LicenseCount)).OrderBy(a => a.ProductId).ToArray();

    private HttpClient Client()
    {
        var client = factory.WithWebHostBuilder(_ => { }).CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        return client;
    }

    [Fact]
    public async Task Api_round_trips_allocations()
    {
        var client = Client();
        var renewal = Renewal("acc-001", "ap-001", "ap-002");
        renewal.ProductAllocations = [Alloc("ap-001", 60), Alloc("ap-002", 40)];

        var created = (await (await client.PostAsJsonAsync("/api/renewals", renewal)).Content.ReadFromJsonAsync<AccountRenewal>())!;
        async Task<AccountRenewal> Get() =>
            (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals"))!.Single(r => r.Id == created.Id);
        Assert.Equal([("ap-001", 60), ("ap-002", 40)], Split(await Get()));

        created.ApplicableProductIds = ["ap-001"];
        created.ProductAllocations = [Alloc("ap-001", 75)];
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/renewals/{created.Id}", created)).StatusCode);
        Assert.Equal([("ap-001", 75)], Split(await Get()));
    }

    [Theory]
    [InlineData(false)] // left out of the JSON
    [InlineData(true)]  // sent as null
    public async Task Edit_keeps_omitted_lists_and_clears_empty_ones(bool asNull)
    {
        var client = Client();
        var renewal = Renewal("acc-001", "ap-001", "ap-002");
        renewal.ProductAllocations = [Alloc("ap-001", 60)];
        var created = (await (await client.PostAsJsonAsync("/api/renewals", renewal)).Content.ReadFromJsonAsync<AccountRenewal>())!;
        async Task<AccountRenewal> Put(Action<JsonObject> change)
        {
            var body = JsonSerializer.SerializeToNode(created, JsonSerializerOptions.Web)!.AsObject();
            change(body);
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/renewals/{created.Id}", body)).StatusCode);
            return (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals"))!.Single(r => r.Id == created.Id);
        }

        var kept = await Put(body =>
        {
            foreach (var name in new[] { "applicableProductIds", "productAllocations" })
                if (asNull) body[name] = null; else body.Remove(name);
        });
        Assert.Equal(["ap-001", "ap-002"], kept.ApplicableProductIds);
        Assert.Equal([("ap-001", 60)], Split(kept));

        var unsplit = await Put(body => { body.Remove("applicableProductIds"); body["productAllocations"] = new JsonArray(); });
        Assert.Equal(["ap-001", "ap-002"], unsplit.ApplicableProductIds);
        Assert.Empty(unsplit.ProductAllocations);

        var cleared = await Put(body => { body["applicableProductIds"] = new JsonArray(); body["productAllocations"] = new JsonArray(); });
        Assert.Empty(cleared.ApplicableProductIds);
        Assert.Empty(cleared.ProductAllocations);
    }

    [Theory]
    [InlineData("ap-001", "ap-002", 10)]     // allocation for a product that isn't applicable
    [InlineData("ap-001", "ap-001", -1)]     // negative
    [InlineData("ap-999", "ap-999", 10)]     // not a product on the account
    public async Task Api_refuses_bad_allocations(string applicable, string allocated, int count)
    {
        var renewal = Renewal("acc-001", applicable);
        renewal.ProductAllocations = [Alloc(allocated, count)];

        var res = await Client().PostAsJsonAsync("/api/renewals", renewal);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("ProductAllocations", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Postgres_repository_round_trips_allocations()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"renewal-allocations-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        async Task<AccountRenewal> Get()
        {
            db.ChangeTracker.Clear();
            return (await repo.GetRenewalsAsync(null)).Single();
        }

        var renewal = Renewal(accountId.ToString(), a, b);
        renewal.ProductAllocations = [Alloc(a, 60)];
        var created = await repo.CreateRenewalAsync(renewal, "lead@example.test");

        var saved = await Get();
        Assert.Equal(new[] { a, b }.Order(), saved.ApplicableProductIds.Order());
        Assert.Equal([(a, 60)], Split(saved)); // b has no split recorded

        saved.ApplicableProductIds = [b];
        saved.ProductAllocations = [Alloc(b, 25)];
        await repo.UpdateRenewalAsync(created.Id, saved, "lead@example.test");

        saved = await Get();
        Assert.Equal([b], saved.ApplicableProductIds);
        Assert.Equal([(b, 25)], Split(saved));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
