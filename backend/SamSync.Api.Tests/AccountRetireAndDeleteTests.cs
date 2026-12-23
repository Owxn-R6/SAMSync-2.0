using System.Net;
using System.Net.Http.Json;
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
/// Only Admins can delete an account. Admin, Lead and CJT can retire one when the customer leaves the
/// service, which keeps all its data for reporting, and can reinstate it.
/// </summary>
public sealed class AccountRetireAndDeleteTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Actor = "lead@example.test";

    private static HttpClient Client(WebApplicationFactory<Program> f, string role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static async Task<Account?> Find(HttpClient client, string id)
        => (await client.GetFromJsonAsync<List<Account>>("/api/accounts"))!.SingleOrDefault(a => a.Id == id);

    [Theory]
    [InlineData("Admin", HttpStatusCode.NoContent)]
    [InlineData("Lead", HttpStatusCode.Forbidden)]
    [InlineData("Consultant", HttpStatusCode.Forbidden)]
    [InlineData("Support", HttpStatusCode.Forbidden)]
    [InlineData("CJT", HttpStatusCode.Forbidden)]
    [InlineData("ReadOnly", HttpStatusCode.Forbidden)]
    public async Task Only_admins_can_delete_an_account(string role, HttpStatusCode expected)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        var res = await client.DeleteAsync("/api/accounts/acc-002");

        Assert.Equal(expected, res.StatusCode);
        Assert.Equal(expected != HttpStatusCode.NoContent, await Find(client, "acc-002") is not null);
    }

    [Fact]
    public async Task Deleting_an_account_takes_its_contacts_products_and_renewals_with_it()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Admin");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/accounts/acc-001")).StatusCode);

        Assert.DoesNotContain((await client.GetFromJsonAsync<List<AccountContact>>("/api/contacts"))!, c => c.AccountId == "acc-001");
        Assert.DoesNotContain((await client.GetFromJsonAsync<List<AccountProduct>>("/api/account-products"))!, p => p.AccountId == "acc-001");
        Assert.DoesNotContain((await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals"))!, r => r.AccountId == "acc-001");
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/accounts/acc-001")).StatusCode);
    }

    [Theory]
    [InlineData("Admin", HttpStatusCode.OK)]
    [InlineData("Lead", HttpStatusCode.OK)]
    [InlineData("CJT", HttpStatusCode.Forbidden)] // CJT never retire or delete (owner decision, 23 Dec)
    [InlineData("Consultant", HttpStatusCode.Forbidden)]
    [InlineData("Support", HttpStatusCode.Forbidden)]
    [InlineData("ReadOnly", HttpStatusCode.Forbidden)]
    public async Task Admin_and_lead_can_retire_and_reinstate(string role, HttpStatusCode expected)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        var retire = await client.PostAsJsonAsync("/api/accounts/acc-001/retire", new RetireAccountRequest { Reason = "Moved to another supplier" });
        Assert.Equal(expected, retire.StatusCode);
        Assert.Equal(expected == HttpStatusCode.OK, (await Find(client, "acc-001"))!.IsRetired);

        var reinstate = await client.PostAsync("/api/accounts/acc-001/reinstate", null);
        Assert.Equal(expected, reinstate.StatusCode);
        Assert.False((await Find(client, "acc-001"))!.IsRetired);
    }

    [Fact]
    public async Task A_retired_account_keeps_its_data_and_stays_in_the_list()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Lead");
        var renewalsBefore = (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals?accountId=acc-001"))!.Count;

        var res = await client.PostAsJsonAsync("/api/accounts/acc-001/retire", new RetireAccountRequest { Reason = "  Customer left  " });
        var retired = (await res.Content.ReadFromJsonAsync<Account>())!;

        Assert.True(retired.IsRetired);
        Assert.Equal("Customer left", retired.RetiredReason);
        Assert.False(string.IsNullOrEmpty(retired.RetiredAt));
        Assert.NotNull(await Find(client, "acc-001"));
        Assert.Equal(renewalsBefore, (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals?accountId=acc-001"))!.Count);
    }

    [Fact]
    public async Task Saving_or_creating_an_account_cannot_change_whether_it_is_retired()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var lead = Client(isolated, "Lead");
        var consultant = Client(isolated, "Consultant");
        await lead.PostAsJsonAsync("/api/accounts/acc-001/retire", new RetireAccountRequest());

        // A Consultant can't retire, so can't reinstate by sending IsRetired = false on a save either.
        var account = (await Find(consultant, "acc-001"))!;
        account.IsRetired = false;
        account.RetiredAt = null;
        Assert.Equal(HttpStatusCode.OK, (await consultant.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        Assert.True((await Find(consultant, "acc-001"))!.IsRetired);

        // ...nor retire one that way.
        var other = (await Find(consultant, "acc-002"))!;
        other.IsRetired = true;
        Assert.Equal(HttpStatusCode.OK, (await consultant.PutAsJsonAsync("/api/accounts/acc-002", other)).StatusCode);
        Assert.False((await Find(consultant, "acc-002"))!.IsRetired);

        var created = await consultant.PostAsJsonAsync("/api/accounts", new Account
        {
            Name = "Brand New Ltd",
            Platform = "Xensam",
            IsRetired = true,
            RetiredReason = "sneaky",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = (await created.Content.ReadFromJsonAsync<Account>())!;
        Assert.False(saved.IsRetired);
        Assert.Null(saved.RetiredReason);
    }

    [Fact]
    public async Task Retire_rejects_an_overlong_reason_and_unknown_accounts()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Admin");

        var tooLong = new RetireAccountRequest { Reason = new string('x', Controllers.AccountsController.MaxRetireReasonLength + 1) };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/accounts/acc-001/retire", tooLong)).StatusCode);
        Assert.False((await Find(client, "acc-001"))!.IsRetired);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/accounts/nope/retire", new RetireAccountRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/accounts/nope/reinstate", null)).StatusCode);
    }

    [Fact]
    public async Task Retire_needs_the_csrf_header()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = isolated.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");

        var res = await client.PostAsJsonAsync("/api/accounts/acc-001/retire", new RetireAccountRequest());

        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Postgres_repository_retires_reinstates_and_deletes()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"account-retire-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Samira Patel", Email = Actor };
        db.Users.Add(lead);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId });
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, FullName = "Pat Lee" });
        db.AccountProducts.Add(new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = accountId, ProductId = Guid.NewGuid() });
        db.AccountRenewals.Add(new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = accountId, StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2027, 1, 1) });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());
        var id = accountId.ToString();

        var retired = (await repo.SetAccountRetiredAsync(id, retired: true, "Contract ended", Actor))!;
        Assert.True(retired.IsRetired);
        Assert.Equal("Samira Patel", retired.RetiredBy);
        Assert.Equal("Contract ended", retired.RetiredReason);
        var row = await db.Accounts.AsNoTracking().SingleAsync();
        Assert.False(row.IsActive); // ORBIT reads is_active
        Assert.NotNull(row.RetiredAt);
        Assert.Null(row.ArchivedAt);
        Assert.Single(await repo.GetAccountsAsync());

        // Retiring twice changes nothing and logs once.
        await repo.SetAccountRetiredAsync(id, retired: true, "Different reason", Actor);
        Assert.Equal("Contract ended", (await repo.GetAccountsAsync()).Single().RetiredReason);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "AccountRetired"));

        var back = (await repo.SetAccountRetiredAsync(id, retired: false, null, Actor))!;
        Assert.False(back.IsRetired);
        Assert.Null(back.RetiredReason);
        row = await db.Accounts.AsNoTracking().SingleAsync();
        Assert.True(row.IsActive);
        Assert.Null(row.RetiredAt);
        Assert.Null(row.RetiredByUserId);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "AccountReinstated"));

        Assert.True(await repo.DeleteAccountAsync(id, Actor));
        db.ChangeTracker.Clear();
        Assert.Empty(await repo.GetAccountsAsync());
        Assert.NotNull((await db.Accounts.SingleAsync()).ArchivedAt);
        Assert.All(await db.Contacts.ToListAsync(), c => Assert.NotNull(c.ArchivedAt));
        Assert.All(await db.AccountProducts.ToListAsync(), p => Assert.NotNull(p.ArchivedAt));
        Assert.All(await db.AccountRenewals.ToListAsync(), r => Assert.NotNull(r.ArchivedAt));
        Assert.Null(await repo.SetAccountRetiredAsync(id, retired: true, null, Actor));
        Assert.False(await repo.DeleteAccountAsync(id, Actor));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
