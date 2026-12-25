extern alias automation;
using automation::SamSync.Automation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>An account manager edited in SAMSync wins over ServiceNow's (owner decision, 22 Dec).</summary>
public sealed class AccountManagerSetLocallyTests
{
    private const string Actor = "consultant@example.test";

    private static ConnectorPolledRecord SnAccount(string manager, int minutes) =>
        new("sn-acct-1", $$"""{"sys_id":"sn-acct-1","number":"ACCT001","name":"Acme Corp","u_account_manager":"{{manager}}"}""",
            DateTimeOffset.UtcNow.AddMinutes(minutes));

    [Fact]
    public async Task Editing_the_account_manager_marks_it_set_by_hand_and_a_later_ServiceNow_sync_keeps_it()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"am-local-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(options);
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Jordan Lee", Email = "jordan@example.test" };
        var accountId = Guid.NewGuid();
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };
        db.AddRange(cjt, conn, new SharedAccount { Id = accountId, Name = "Acme", IsActive = true },
            new SamAccountProfile { AccountId = accountId, CjtContactUserId = cjt.Id });
        await db.SaveChangesAsync();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", [SnAccount("Bob", 0)]);
        var identifier = await db.AccountIdentifiers.SingleAsync();
        identifier.AccountId = accountId;
        identifier.MappingStatus = "Mapped";
        await db.SaveChangesAsync();
        await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", []);
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), new NoOpOutboundSyncDispatcher());

        var account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal(("Bob", null, "Jordan Lee"), (account.AccountManager, account.AccountManagerSetLocallyAt, account.CjtContact));

        // A save that leaves the account manager alone doesn't take it from ServiceNow
        account.DeviceCount = 5;
        Assert.Null((await repo.UpdateAccountAsync(account.Id, account, Actor))!.AccountManagerSetLocallyAt);
        // Nor does the same name in other letters or spacing (issue #489: db/099 stores it as the listed spelling)
        account.AccountManager = "  BOB ";
        Assert.Null((await repo.UpdateAccountAsync(account.Id, account, Actor))!.AccountManagerSetLocallyAt);

        account.AccountManager = "Carol";
        var saved = (await repo.UpdateAccountAsync(account.Id, account, Actor))!;
        Assert.NotNull(saved.AccountManagerSetLocallyAt);
        Assert.Equal("Jordan Lee", saved.CjtContact);

        await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", [SnAccount("Dan", 1)]);
        db.ChangeTracker.Clear();
        account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal("Carol", account.AccountManager);
        Assert.NotNull(account.AccountManagerSetLocallyAt);
    }

    // Issue #489: the type-ahead's names, one per person whatever the spacing or case (Postgres keeps them in db/099)
    [Fact]
    public async Task The_in_memory_account_manager_names_merge_spacing_and_case_variants()
    {
        var store = new InMemoryStore();
        store.Accounts.Clear();
        store.Accounts.AddRange([new Account { AccountManager = "Jane Doe" }, new Account { AccountManager = " jane   DOE" },
            new Account { AccountManager = "" }, new Account { AccountManager = "Sam Lee" }]);
        Assert.Equal(["Jane Doe", "Sam Lee"], await new InMemorySamSyncRepository(store).GetAccountManagersAsync());
    }

    // Issue #535: ITXM Specialist works like the account manager in memory too: any name, the listed spelling for a new one
    [Fact]
    public async Task The_in_memory_itxm_specialist_takes_any_name_and_the_listed_spelling()
    {
        var store = new InMemoryStore();
        store.Accounts.Clear();
        store.Accounts.AddRange([new Account { Id = "a", Name = "A", ItxmSpecialist = "Dana Free" }, new Account { Id = "b", Name = "B" }]);
        var repo = new InMemorySamSyncRepository(store);

        var b = await repo.UpdateAccountAsync("b", new Account { Id = "b", Name = "B", ItxmSpecialist = "  dana   FREE " }, Actor);
        Assert.Equal("Dana Free", b!.ItxmSpecialist);
        var a = await repo.UpdateAccountAsync("a", new Account { Id = "a", Name = "A", ItxmSpecialist = "DANA FREE" }, Actor);
        Assert.Equal("DANA FREE", a!.ItxmSpecialist);   // only the case of its own name changed, so it's kept
        await repo.UpdateAccountAsync("b", new Account { Id = "b", Name = "B", ItxmSpecialist = "Not A User" }, Actor);
        Assert.Equal(["DANA FREE", "Not A User"], await repo.GetItxmSpecialistsAsync());
    }
}
