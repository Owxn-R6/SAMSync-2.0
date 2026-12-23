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
/// Platform, platform location, managed service type, HOT level and billing schedule are dropdowns.
/// The API only accepts their fixed choices, and platform and location must be saved.
/// </summary>
public sealed class AccountDropdownFieldsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Actor = "consultant@example.test";

    private static HttpClient Client(WebApplicationFactory<Program> f)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");
        return client;
    }

    private static async Task<Account> Seeded(HttpClient client, string id = "acc-001")
        => (await client.GetFromJsonAsync<List<Account>>("/api/accounts"))!.Single(a => a.Id == id);

    [Theory]
    [InlineData("Snow Atlas", "UK South")]
    [InlineData("Snow Atlas", "West Europe")]
    [InlineData("SLM", "Local")]
    [InlineData("SLM", "Dedicated")]
    [InlineData("SPE", "")]
    [InlineData("SPE", "2")]
    [InlineData("SPE", "5")]
    [InlineData("Flexera One", "")]
    [InlineData("Xensam", "")]
    public void Allowed_platform_and_location_pairs_pass(string platform, string location)
    {
        var account = new Account { Name = "Example", Platform = platform, PlatformLocation = location };
        Assert.Empty(AccountFieldOptions.Validate(account, existing: null));
    }

    [Fact]
    public void A_new_managed_service_type_needs_a_managed_account()
    {
        var notManaged = new Account { Name = "Example", ManagedServiceType = "Tier 1" };
        Assert.True(AccountFieldOptions.Validate(notManaged, existing: new Account { Name = "Example" }).ContainsKey(nameof(Account.ManagedServiceType)));
        Assert.Empty(AccountFieldOptions.Validate(new Account { Name = "Example", ManagedServiceType = "Tier 1", IsManagedService = true }, existing: null));
        // A type saved before the rule doesn't block other edits.
        Assert.Empty(AccountFieldOptions.Validate(notManaged, existing: new Account { Name = "Example", ManagedServiceType = "Tier 1" }));
    }

    [Theory]
    [InlineData("Snow Atlas", "Local")]        // SLM location on Atlas
    [InlineData("SLM", "UK South")]            // Atlas location on SLM
    [InlineData("Xensam", "UK South")]         // platform with no location
    [InlineData("SPE", "Dedicated")]
    [InlineData("SPE", "1")]
    [InlineData("", "UK South")]               // no platform
    [InlineData("Snow Atlas", "uk south")]     // wrong case
    public void Location_that_does_not_fit_the_platform_is_rejected(string platform, string location)
    {
        var errors = AccountFieldOptions.Validate(new Account { Platform = platform, PlatformLocation = location }, existing: null);
        Assert.True(errors.ContainsKey(nameof(Account.PlatformLocation)));
    }

    [Fact]
    public async Task Put_rejects_values_that_are_not_in_the_dropdowns()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var account = await Seeded(client);

        foreach (var change in new Action<Account>[]
        {
            a => a.Platform = "Made Up Platform",
            a => a.ManagedServiceType = "Tier 3",
            a => a.HotEscalationLevel = "<script>alert(1)</script>",
            a => { a.Platform = "Xensam"; a.PlatformLocation = "UK South"; },
        })
        {
            var copy = await Seeded(client);
            change(copy);
            var res = await client.PutAsJsonAsync($"/api/accounts/{account.Id}", copy);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        // Nothing was changed by the rejected requests.
        var after = await Seeded(client);
        Assert.Equal(account.Platform, after.Platform);
        Assert.Equal(account.ManagedServiceType, after.ManagedServiceType);
        Assert.Equal(account.HotEscalationLevel, after.HotEscalationLevel);
    }

    [Fact]
    public async Task Post_rejects_values_that_are_not_in_the_dropdowns()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);

        var res = await client.PostAsJsonAsync("/api/accounts", new Account { Name = "New Co", Platform = "SLM", PlatformLocation = "West Europe" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var ok = await client.PostAsJsonAsync("/api/accounts", new Account { Name = "New Co", Platform = "SLM", PlatformLocation = "Dedicated", HotEscalationLevel = "Amber" });
        Assert.True(ok.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Older_values_sent_back_unchanged_are_still_accepted()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var account = await Seeded(client);
        Assert.DoesNotContain(account.Platform, AccountFieldOptions.Platforms); // seeded before the dropdowns

        account.DeviceCount += 1;
        var res = await client.PutAsJsonAsync($"/api/accounts/{account.Id}", account);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        account.ManagedServiceType = "Tier 2";
        account.HotEscalationLevel = "Red";
        res = await client.PutAsJsonAsync($"/api/accounts/{account.Id}", account);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var after = await Seeded(client);
        Assert.Equal("Tier 2", after.ManagedServiceType);
        Assert.Equal("Red", after.HotEscalationLevel);
    }

    [Fact]
    public async Task Put_to_unknown_account_is_not_found()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var res = await client.PutAsJsonAsync("/api/accounts/acc-missing", new Account { Name = "X" });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Renewal_billing_schedule_must_be_one_or_three_years()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);

        var renewal = new AccountRenewal
        {
            AccountId = "acc-001", BillingSchedule = "Monthly", DealLength = "1 Year",
            StartDate = "2027-01-01", EndDate = "2027-12-31", LicenseCount = 10
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/renewals", renewal)).StatusCode);

        renewal.BillingSchedule = "3 Years";
        Assert.True((await client.PostAsJsonAsync("/api/renewals", renewal)).IsSuccessStatusCode);

        // A renewal saved with an older schedule can still be edited without changing it.
        var seeded = (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals"))!.Single(r => r.Id == "ren-001");
        seeded.Note = "Edited";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/renewals/{seeded.Id}", seeded)).StatusCode);
        seeded.BillingSchedule = "Weekly";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/renewals/{seeded.Id}", seeded)).StatusCode);
    }

    [Fact]
    public async Task Postgres_repository_saves_platform_location_and_vendors()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"account-dropdowns-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        // The seeded SLM row (renamed by db/015) must be reused, not duplicated.
        var slm = new SamLookupItem { Id = Guid.NewGuid(), Category = "Platform", Code = "snow_slm", DisplayName = "SLM" };
        db.LookupCatalog.Add(slm);
        await db.SaveChangesAsync();

        var created = await repo.CreateAccountAsync(new Account { Name = "Contoso", Platform = "Snow Atlas", PlatformLocation = "UK South" }, Actor);
        db.ChangeTracker.Clear();
        var saved = (await repo.GetAccountsAsync()).Single(a => a.Id == created.Id);
        Assert.Equal("Snow Atlas", saved.Platform);
        Assert.Equal("UK South", saved.PlatformLocation);

        saved.Platform = "SLM";
        saved.PlatformLocation = "Dedicated";
        saved.Vendors = "Microsoft, Oracle";
        await repo.UpdateAccountAsync(saved.Id, saved, Actor);
        db.ChangeTracker.Clear();
        saved = (await repo.GetAccountsAsync()).Single(a => a.Id == created.Id);
        Assert.Equal("SLM", saved.Platform);
        Assert.Equal("Dedicated", saved.PlatformLocation);
        Assert.Equal("Microsoft, Oracle", saved.Vendors);
        Assert.Single(await db.LookupCatalog.Where(l => l.Category == "Platform" && l.DisplayName == "SLM").ToListAsync());

        saved.Platform = "Xensam";
        saved.PlatformLocation = "";
        await repo.UpdateAccountAsync(saved.Id, saved, Actor);
        db.ChangeTracker.Clear();
        saved = (await repo.GetAccountsAsync()).Single(a => a.Id == created.Id);
        Assert.Equal("Xensam", saved.Platform);
        Assert.Equal(string.Empty, saved.PlatformLocation);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}

public sealed class ProductCatalogTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string role = "Consultant")
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static AccountProduct Product(string name, string set = "Made up set", string vendor = "Made up vendor") => new()
    {
        AccountId = "acc-001", ProductName = name, ProductSet = set, ProductVendor = vendor, OrderReference = "ORD-1"
    };

    [Fact]
    public void Catalogue_has_unique_names_and_every_entry_has_a_set_and_vendor()
    {
        Assert.Equal(100, ProductCatalog.Products.Count);
        Assert.Equal(ProductCatalog.Products.Count, ProductCatalog.Products.Select(p => p.ProductName).Distinct().Count());
        Assert.All(ProductCatalog.Products, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.ProductSet));
            Assert.False(string.IsNullOrWhiteSpace(p.ProductVendor));
            Assert.Equal(p.ProductName.Trim(), p.ProductName);
        });
        Assert.NotNull(ProductCatalog.Find("Box (Atlas Connector)"));
        Assert.NotNull(ProductCatalog.Find("Box (SIM Connector)"));
        Assert.Null(ProductCatalog.Find("Box"));
    }

    [Theory]
    [InlineData("Consultant")]
    [InlineData("ReadOnly")]
    public async Task Anyone_who_can_read_accounts_can_read_the_catalogue(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var list = await Client(isolated, role).GetFromJsonAsync<List<CatalogProduct>>("/api/account-products/catalog");
        Assert.Equal(ProductCatalog.Products.Count, list!.Count);
    }

    [Fact]
    public async Task Added_product_takes_its_set_and_vendor_from_the_catalogue()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);

        var res = await client.PostAsJsonAsync("/api/account-products", Product("Aternity (Digital Employee Experience)"));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var saved = (await res.Content.ReadFromJsonAsync<AccountProduct>())!;
        Assert.Equal("DEX", saved.ProductSet);
        Assert.Equal("Riverbed", saved.ProductVendor);
    }

    [Theory]
    [InlineData("Not A Real Product")]
    [InlineData("Box")]                              // ambiguous: must say which set
    [InlineData("<img src=x onerror=alert(1)>")]
    public async Task Product_not_in_the_catalogue_is_rejected(string name)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsJsonAsync("/api/account-products", Product(name));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Older_product_can_be_edited_but_not_renamed_to_something_off_the_list()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var old = (await client.GetFromJsonAsync<List<AccountProduct>>("/api/account-products"))!.Single(p => p.Id == "ap-001");
        Assert.Null(ProductCatalog.Find(old.ProductName));

        old.TestingNote = "Still fine";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/account-products/ap-001", old)).StatusCode);

        old.ProductName = "Something Else";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/account-products/ap-001", old)).StatusCode);
    }
}

/// <summary>
/// SAM Support, Analyst Aligned and L3 Escalation are picked from the Intelligence Analyst list and
/// ITXM Specialist from the ITXM Specialist list, as in SAMSync 1.x. Admins and Leads manage the lists.
/// </summary>
public sealed class AccountPeopleListsTests(WebApplicationFactory<Program> factory)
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

    [Theory]
    [InlineData("Consultant")]
    [InlineData("Support")]
    [InlineData("CJT")]
    [InlineData("ReadOnly")]
    public async Task Only_admins_and_leads_can_change_the_lists(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/account-field-lists/intelligence-analysts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/account-field-lists/intelligence-analysts", new { name = "Eve" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/account-field-lists/intelligence-analysts/ia-001")).StatusCode);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Lead")]
    public async Task Admins_and_leads_can_add_and_remove_names(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        var added = await client.PostAsJsonAsync("/api/account-field-lists/itxm-specialists", new { name = "  Jordan Blake " });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var item = (await added.Content.ReadFromJsonAsync<AccountFieldListItem>())!;
        Assert.Equal("Jordan Blake", item.Name);

        // Adding the same name again doesn't make a second entry.
        var again = (await (await client.PostAsJsonAsync("/api/account-field-lists/itxm-specialists", new { name = "jordan blake" }))
            .Content.ReadFromJsonAsync<AccountFieldListItem>())!;
        Assert.Equal(item.Id, again.Id);

        var list = await client.GetFromJsonAsync<List<AccountFieldListItem>>("/api/account-field-lists/itxm-specialists");
        Assert.Single(list!, i => i.Name == "Jordan Blake");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/account-field-lists/itxm-specialists/{item.Id}")).StatusCode);
        list = await client.GetFromJsonAsync<List<AccountFieldListItem>>("/api/account-field-lists/itxm-specialists");
        Assert.DoesNotContain(list!, i => i.Name == "Jordan Blake");
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/account-field-lists/itxm-specialists/{item.Id}")).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Bad\u0000Name")]
    public async Task Blank_or_control_character_names_are_rejected(string name)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated, "Admin").PostAsJsonAsync("/api/account-field-lists/intelligence-analysts", new { name });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Overlong_name_and_unknown_list_are_rejected()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Admin");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/account-field-lists/intelligence-analysts", new { name = new string('a', 121) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/account-field-lists/users")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/account-field-lists/Platform", new { name = "Evil" })).StatusCode);
    }

    [Fact]
    public async Task People_fields_must_come_from_their_list()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");
        Account Fresh() => client.GetFromJsonAsync<List<Account>>("/api/accounts").Result!.Single(a => a.Id == "acc-001");

        // ITXM picks from the ITXM list, not the analyst list, and vice versa.
        var a = Fresh(); a.ItxmSpecialist = "Hannah Wright";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);
        a = Fresh(); a.L3Escalation = "Daniel Cho";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);
        a = Fresh(); a.SamSupportOwner = "Someone Made Up";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);

        a = Fresh();
        a.SamSupportOwner = "Liam Turner";
        a.IntelligenceAnalyst = "Samira Patel";
        a.L3Escalation = "Hannah Wright";
        a.ItxmSpecialist = "Daniel Cho";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);
        var saved = Fresh();
        Assert.Equal("Liam Turner", saved.SamSupportOwner);
        Assert.Equal("Hannah Wright", saved.L3Escalation);

        // Clearing a field is allowed.
        saved.L3Escalation = "";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", saved)).StatusCode);
    }

    [Fact]
    public async Task Postgres_repository_saves_people_from_the_lists_and_falls_back_to_older_user_links()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"account-people-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var oldUser = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Brooks", Email = "casey@example.test" };
        db.Users.Add(oldUser);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso" });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId, SamSupportUserId = oldUser.Id, ItxmSpecialistUserId = oldUser.Id });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        // Set before the lists: shown from the user link.
        var account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal("Casey Brooks", account.SamSupportOwner);

        var analyst = await repo.AddFieldListItemAsync(AccountFieldOptions.IntelligenceAnalystCategory, "Priya Shah", Actor);
        await repo.AddFieldListItemAsync(AccountFieldOptions.ItxmSpecialistCategory, "Tom Reid", Actor);
        Assert.Equal(["Priya Shah"], (await repo.GetFieldListAsync(AccountFieldOptions.IntelligenceAnalystCategory)).Select(i => i.Name));

        account.SamSupportOwner = "Priya Shah";
        account.L3Escalation = "Priya Shah";
        account.ItxmSpecialist = "Casey Brooks"; // older value sent back unchanged: kept
        await repo.UpdateAccountAsync(account.Id, account, Actor);
        db.ChangeTracker.Clear();

        account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal("Priya Shah", account.SamSupportOwner);
        Assert.Equal("Priya Shah", account.L3Escalation);
        Assert.Equal("Casey Brooks", account.ItxmSpecialist);
        var profile = await db.AccountProfiles.SingleAsync();
        Assert.Null(profile.SamSupportUserId);
        Assert.Equal(oldUser.Id, profile.ItxmSpecialistUserId);

        // Taking a name off the list leaves accounts that use it alone.
        Assert.True(await repo.RemoveFieldListItemAsync(AccountFieldOptions.IntelligenceAnalystCategory, analyst.Id, Actor));
        Assert.Empty(await repo.GetFieldListAsync(AccountFieldOptions.IntelligenceAnalystCategory));
        db.ChangeTracker.Clear();
        Assert.Equal("Priya Shah", (await repo.GetAccountsAsync()).Single().SamSupportOwner);

        // Adding it back restores the same entry.
        var back = await repo.AddFieldListItemAsync(AccountFieldOptions.IntelligenceAnalystCategory, "priya shah", Actor);
        Assert.Equal(analyst.Id, back.Id);

        account = (await repo.GetAccountsAsync()).Single();
        account.ItxmSpecialist = "Tom Reid";
        account.SamSupportOwner = "";
        await repo.UpdateAccountAsync(account.Id, account, Actor);
        db.ChangeTracker.Clear();
        account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal("Tom Reid", account.ItxmSpecialist);
        Assert.Equal(string.Empty, account.SamSupportOwner);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
