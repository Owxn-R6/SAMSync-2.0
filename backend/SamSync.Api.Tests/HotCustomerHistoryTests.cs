using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>HOT customer history (db/028): making a customer HOT opens a spell, removing HOT closes it, "HOT since" is editable.</summary>
public sealed class HotCustomerHistoryTests
{
    private const string Actor = "lead@example.test";

    [Fact]
    public async Task Hot_on_opens_a_spell_hot_since_moves_it_and_hot_off_closes_it_with_its_length()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"hot-{Guid.NewGuid():N}").Options;
        await using var db = new SamSyncDbContext(options);
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Samira Patel", Email = Actor });
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());
        var id = accountId.ToString();

        var account = (await repo.GetAccountsAsync()).Single();
        Assert.Null(account.HotSince);

        account.IsHotCustomer = true;
        account.HotEscalationLevel = "Red";
        account.HotReason = "Audit letter from Oracle";
        account = (await repo.UpdateAccountAsync(id, account, Actor))!;
        Assert.NotNull(account.HotSince);
        Assert.Equal("Audit letter from Oracle", account.HotReason);
        var spell = await db.HotCustomerPeriods.SingleAsync();
        Assert.Null(spell.EndedAt);
        Assert.Equal("Red", spell.LevelAtStart);
        Assert.Equal("Audit letter from Oracle", spell.Reason);

        // Saving again with the same "HOT since" (as the page round-trips it) neither moves it nor opens another spell
        var started = spell.StartedAt;
        account = (await repo.UpdateAccountAsync(id, account, Actor))!;
        Assert.Equal(started, (await db.HotCustomerPeriods.SingleAsync()).StartedAt);

        var tenDaysAgo = new DateTimeOffset(SamSyncOrbit.SharedData.LondonClock.Today().AddDays(-10).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        account.HotSince = tenDaysAgo.ToString("yyyy-MM-dd");
        account = (await repo.UpdateAccountAsync(id, account, Actor))!;
        Assert.Equal(tenDaysAgo.UtcDateTime.Date, (await db.HotCustomerPeriods.SingleAsync()).StartedAt!.Value.UtcDateTime.Date);
        Assert.Equal(tenDaysAgo.UtcDateTime.Date, (await repo.GetAccountsAsync()).Single().HotSince is string s ? DateTimeOffset.Parse(s).UtcDateTime.Date : default);

        account.IsHotCustomer = false;
        account.HotResolution = "Audit closed with no findings";
        account = (await repo.UpdateAccountAsync(id, account, Actor))!;
        Assert.Null(account.HotSince);
        Assert.Null(account.HotReason);
        Assert.Null(account.HotResolution);

        var history = Assert.Single(await repo.GetHotHistoryAsync());
        Assert.NotNull(history.EndedAt);
        Assert.Equal("Contoso", history.AccountName);
        Assert.Equal("Samira Patel", history.StartedBy);
        Assert.Equal("Samira Patel", history.EndedBy);
        Assert.InRange(history.DurationDays!.Value, 9, 10);
        Assert.Equal("Audit letter from Oracle", history.Reason);
        Assert.Equal("Audit closed with no findings", history.Resolution);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "HotCustomerActivated"));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "HotCustomerRemoved"));

        // HOT again: a second spell, the first one stays in the history
        account.IsHotCustomer = true;
        account.HotReason = "Renewal at risk";
        await repo.UpdateAccountAsync(id, account, Actor);
        Assert.Equal(2, (await repo.GetHotHistoryAsync()).Count);
        Assert.Equal("Renewal at risk", (await repo.GetHotHistoryAsync())[0].Reason);
        Assert.Equal(1, await db.HotCustomerPeriods.CountAsync(h => h.EndedAt == null));
    }

    [Fact]
    public async Task An_account_from_the_servicenow_sync_with_no_profile_can_still_be_made_hot()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"hot-np-{Guid.NewGuid():N}").Options;
        await using var db = new SamSyncDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Fabrikam Ltd", IsActive = true });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var account = (await repo.GetAccountsAsync()).Single();
        account.IsHotCustomer = true;
        account.HotEscalationLevel = "Red";
        account.HotReason = "Licence shortfall";
        await repo.UpdateAccountAsync(account.Id, account, Actor);

        var saved = (await repo.GetAccountsAsync()).Single();
        Assert.True(saved.IsHotCustomer);
        Assert.Equal("Red", saved.HotEscalationLevel);
        Assert.Equal("Licence shortfall", saved.HotReason);
        Assert.Single(await db.AccountProfiles.ToListAsync());
    }

    [Fact]
    public void Making_a_customer_hot_needs_a_reason_but_staying_hot_does_not()
    {
        var hot = new Account { Name = "Contoso", IsHotCustomer = true, HotEscalationLevel = "Red" };
        Assert.True(AccountFieldOptions.Validate(hot, existing: new Account { Name = "Contoso" }).ContainsKey(nameof(Account.HotReason)));
        Assert.True(AccountFieldOptions.Validate(hot, existing: null).ContainsKey(nameof(Account.HotReason)));
        Assert.False(AccountFieldOptions.Validate(hot, existing: new Account { Name = "Contoso", IsHotCustomer = true }).ContainsKey(nameof(Account.HotReason)));
        hot.HotReason = "Escalated by the CIO";
        Assert.False(AccountFieldOptions.Validate(hot, existing: null).ContainsKey(nameof(Account.HotReason)));
    }

    [Theory]
    [InlineData("Amber", null, true)]
    [InlineData("Orange", null, false)]
    [InlineData("Red", "2020-01-01", true)]
    [InlineData("Red", "2999-01-01", false)]
    [InlineData("Red", "not a date", false)]
    public void Hot_level_is_red_amber_or_green_and_hot_since_is_a_past_date(string level, string? since, bool valid)
    {
        var errors = AccountFieldOptions.Validate(
            new Account { Name = "Contoso", IsHotCustomer = true, HotEscalationLevel = level, HotSince = since, HotReason = "Escalated" }, existing: null);
        Assert.Equal(valid, !errors.ContainsKey(nameof(Account.HotEscalationLevel)) && !errors.ContainsKey(nameof(Account.HotSince)));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
