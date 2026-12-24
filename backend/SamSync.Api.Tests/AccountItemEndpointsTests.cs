using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Contacts and account products feed a document's Users and Connectors tabs. They used to live
/// only in the browser; these tests check they are saved through the API and come back on reload.
/// </summary>
public sealed class AccountItemEndpointsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Actor = "consultant@example.test";

    private static HttpClient Client(WebApplicationFactory<Program> f, string? role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        if (role is not null) client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static object NewContact(string name, string accountId = "acc-001", string permission = "User", string lastActive = "2026-12-01") => new
    {
        accountId,
        fullName = name,
        email = "jo.bloggs@example.test",
        applicationUsername = "jbloggs",
        applicationRole = "Service Desk Lead",
        accountPermission = permission,
        inviteDate = "2026-01-10",
        lastActivityDate = lastActive,
        isLeadContact = false
    };

    private static object NewProduct(string name, string accountId = "acc-001") => new
    {
        accountId,
        productName = name,
        productSet = "SIM Connectors",
        productVendor = "Flexera / Snow",
        orderReference = "ORD-12345",
        schedule = "Annual",
        passedAggregationTest = true,
        passedPortalTest = false,
        testingNote = "Portal test waiting on SSO change."
    };

    [Theory]
    [InlineData("Consultant")]
    [InlineData("CJT")] // CJT create and update everything (owner decision, 23 Dec)
    public async Task Consultant_and_cjt_can_add_and_edit_contacts_and_they_come_back_from_get(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        var created = await client.PostAsJsonAsync("/api/contacts", NewContact("Jo Bloggs", lastActive: "2025-01-01"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var contact = (await created.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)contact["flagOnHealthcheck"]!); // inactive for over 90 days

        contact["accountPermission"] = "Administrator";
        contact["isLeadContact"] = true;
        contact["accountId"] = "acc-002";
        var put = await client.PutAsJsonAsync($"/api/contacts/{(string)contact["id"]!}", contact);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var all = await client.GetFromJsonAsync<JsonArray>("/api/contacts");
        var saved = all!.Single(c => (string?)c!["fullName"] == "Jo Bloggs")!;
        Assert.Equal("Administrator", (string?)saved["accountPermission"]);
        Assert.Equal("acc-001", (string?)saved["accountId"]); // can't move to another account
        // Only one lead contact per account.
        Assert.Single(all!, c => (string?)c!["accountId"] == "acc-001" && (bool)c["isLeadContact"]!);

        // Issue #180: removing takes it off the account (not for CJT: it's a delete); a reason longer than the audit allows is refused
        var id = (string)contact["id"]!;
        if (role == "CJT")
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/contacts/{id}")).StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync($"/api/contacts/{id}?reason={new string('x', 501)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/contacts/{id}?reason=Left")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/contacts/{id}")).StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonArray>("/api/contacts"))!, c => (string?)c!["id"] == id);
    }

    [Fact]
    public async Task Consultant_can_add_and_edit_account_products()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");

        var created = await client.PostAsJsonAsync("/api/account-products", NewProduct("Adobe Creative Cloud (SIM Connector)"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = (await created.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Northbridge Financial Group", (string?)product["accountName"]);

        product["passedPortalTest"] = true;
        var put = await client.PutAsJsonAsync($"/api/account-products/{(string)product["id"]!}", product);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var all = await client.GetFromJsonAsync<JsonArray>("/api/account-products");
        var saved = all!.Single(p => (string?)p!["productName"] == "Adobe Creative Cloud (SIM Connector)")!;
        Assert.True((bool)saved["passedPortalTest"]!);
        Assert.Equal("Portal test waiting on SSO change.", (string?)saved["testingNote"]);
    }

    [Theory]
    [InlineData("ReadOnly")]
    public async Task Roles_without_account_write_cannot_change_contacts_or_products(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/contacts", NewContact("Nope"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/contacts/cnt-001", NewContact("Nope"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/contacts/cnt-001")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/account-products", NewProduct("Nope"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/account-products/ap-001", NewProduct("Nope"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/contacts")).StatusCode);
    }

    [Fact]
    public async Task Invalid_contacts_and_products_are_rejected()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/contacts", NewContact("  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/contacts", NewContact("X", permission: "Owner"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/contacts", NewContact("X", lastActive: "yesterday"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/contacts", NewContact("X", accountId: "acc-missing"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/contacts/cnt-missing", NewContact("X"))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/account-products", NewProduct(""))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/account-products", NewProduct("X", accountId: "acc-missing"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/account-products/ap-missing", NewProduct("X"))).StatusCode);
    }

    [Fact]
    public async Task New_catalogue_product_is_saved_before_the_account_product_that_uses_it()
    {
        // Postgres enforces account_products_product_id_fkey but the EF model has no relationship,
        // so a new product and its account product must not go in the same SaveChanges batch.
        var batches = new BatchRecorder();
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"account-items-order-{Guid.NewGuid():N}")
            .AddInterceptors(batches)
            .Options;
        await using var db = new PlatformDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Adatum Borough Council" });
        await db.SaveChangesAsync();
        batches.Added.Clear();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var result = await repo.CreateAccountProductAsync(new AccountProduct
        {
            AccountId = accountId.ToString(), ProductName = "Salesforce SIM Connector", ProductSet = "Connector"
        }, Actor);

        Assert.Equal(AccountItemMutationStatus.Success, result.Status);
        var productBatch = batches.Added.FindIndex(b => b.Contains(nameof(SharedProduct)));
        var accountProductBatch = batches.Added.FindIndex(b => b.Contains(nameof(SharedAccountProduct)));
        Assert.True(productBatch >= 0 && accountProductBatch > productBatch,
            $"product saved in batch {productBatch}, account product in batch {accountProductBatch}");
    }

    private sealed class BatchRecorder : SaveChangesInterceptor
    {
        public List<HashSet<string>> Added { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Added.Add(eventData.Context!.ChangeTracker.Entries()
                .Where(e => e.State == EntityState.Added)
                .Select(e => e.Entity.GetType().Name)
                .ToHashSet());
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Postgres_repository_saves_contacts_and_reuses_catalogue_products()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"account-items-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Pharma" });
        var existingProduct = new SharedProduct { Id = Guid.NewGuid(), ProductName = "SIM Connector - Microsoft 365", ProductSet = "SIM Connectors", ProductVendor = "Flexera / Snow", IsConnector = true };
        db.Products.Add(existingProduct);
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var first = await repo.CreateContactAsync(new AccountContact
        {
            AccountId = accountId.ToString(), FullName = "Priya Shah", AccountPermission = "Administrator",
            ApplicationRole = "IT Asset Manager", LastActivityDate = "2026-01-02", IsLeadContact = true
        }, Actor);
        Assert.Equal(AccountItemMutationStatus.Success, first.Status);
        Assert.True(first.Contact!.FlagOnHealthcheck);

        var second = await repo.CreateContactAsync(new AccountContact
        {
            AccountId = accountId.ToString(), FullName = "Tom Reid", AccountPermission = "User",
            LastActivityDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), IsLeadContact = true
        }, Actor);
        Assert.False(second.Contact!.FlagOnHealthcheck);

        db.ChangeTracker.Clear();
        var contacts = await repo.GetContactsAsync();
        Assert.Equal(2, contacts.Count);
        Assert.Equal("Tom Reid", contacts.Single(c => c.IsLeadContact).FullName);
        Assert.Equal("IT Asset Manager", contacts.Single(c => c.FullName == "Priya Shah").ApplicationRole);

        var reused = await repo.CreateAccountProductAsync(new AccountProduct
        {
            AccountId = accountId.ToString(), ProductName = "SIM Connector - Microsoft 365", ProductSet = "ignored",
            OrderReference = "ORD-1", PassedAggregationTest = true
        }, Actor);
        var added = await repo.CreateAccountProductAsync(new AccountProduct
        {
            AccountId = accountId.ToString(), ProductName = "Snow Atlas Platform", ProductSet = "Snow Core", ProductVendor = "Flexera / Snow"
        }, Actor);
        Assert.Equal(AccountItemMutationStatus.Success, reused.Status);
        Assert.Equal("SIM Connectors", reused.Product!.ProductSet);
        Assert.Equal("Contoso Pharma", added.Product!.AccountName);
        Assert.Equal(2, await db.Products.CountAsync());

        var edit = reused.Product;
        edit.PassedPortalTest = true;
        edit.TestingNote = "Both tests green.";
        Assert.Equal(AccountItemMutationStatus.Success, (await repo.UpdateAccountProductAsync(edit.Id, edit, Actor)).Status);

        db.ChangeTracker.Clear();
        var products = await repo.GetAccountProductsAsync();
        var saved = products.Single(p => p.ProductName == "SIM Connector - Microsoft 365");
        Assert.True(saved.PassedPortalTest);
        Assert.Equal("Both tests green.", saved.TestingNote);
        Assert.Equal(5, await db.AuditLogs.CountAsync());

        var badAccount = await repo.CreateContactAsync(new AccountContact { AccountId = Guid.NewGuid().ToString(), FullName = "X" }, Actor);
        Assert.Equal(AccountItemMutationStatus.AccountNotFound, badAccount.Status);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
