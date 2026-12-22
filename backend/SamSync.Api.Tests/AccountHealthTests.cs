using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #172: each health signal fires exactly at its threshold, and an account with no data is Green.</summary>
public sealed class AccountHealthTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // Mid-month so "this month" and the 90 days before it are both clear
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly HealthScoreSettings S = new();
    private static readonly Account Acc = new() { Id = "a1", Name = "Contoso" };

    private static string Ago(int days) => Now.AddDays(-days).ToString("yyyy-MM-dd");
    private static SupportCase Case(int openedDaysAgo, string priority = "P3", bool open = true)
        => new() { AccountId = "a1", OpenedAt = Ago(openedDaysAgo), Priority = priority, IsActive = open };

    private static AccountHealth Health(IReadOnlyList<SupportCase>? cases = null, IReadOnlyList<AccountRenewal>? renewals = null,
        IReadOnlyList<AccountContact>? contacts = null, IReadOnlyList<HotCustomerPeriod>? hot = null, Account? account = null)
        => AccountHealthRules.ComputeOne(account ?? Acc, cases ?? [], renewals ?? [], contacts ?? [], hot ?? [], S, Now);

    private static bool Fired(AccountHealth h, string key) => h.Signals.Single(s => s.Key == key).Fired;

    [Fact]
    public void An_account_with_no_data_is_green_at_100()
    {
        var h = Health();
        Assert.Equal((100, "Green"), (h.Score, h.Rag));
        Assert.All(h.Signals, s => Assert.False(s.Fired));
    }

    [Fact]
    public void Open_p1_or_p2_fires_but_p3_and_closed_ones_do_not()
    {
        Assert.False(Fired(Health([Case(1, "P3"), Case(1, "P1", open: false)]), "highPriorityCases"));
        var h = Health([Case(1, "P2")]);
        Assert.True(Fired(h, "highPriorityCases"));
        Assert.Equal((75, "Amber"), (h.Score, h.Rag));
    }

    [Fact]
    public void Aged_cases_fire_from_the_threshold_day()
    {
        Assert.False(Fired(Health([Case(S.AgedCaseDays - 1)]), "agedCases"));
        Assert.True(Fired(Health([Case(S.AgedCaseDays)]), "agedCases"));
        Assert.False(Fired(Health([Case(S.AgedCaseDays + 5, open: false)]), "agedCases"));
    }

    [Fact]
    public void A_spike_needs_the_minimum_count_and_the_percentage_of_the_average()
    {
        // Two below the minimum after a quiet quarter: no spike; three: spike
        Assert.False(Fired(Health([Case(1), Case(2)]), "caseSpike"));
        Assert.True(Fired(Health([Case(1), Case(2), Case(3)]), "caseSpike"));
        // Average of 2 a month (6 in the prior 90 days): 3 this month is exactly 150%, so fires
        var prior = Enumerable.Range(20, 6).Select(d => Case(d, open: false)).ToList();
        Assert.True(Fired(Health([.. prior, Case(1), Case(2), Case(3)]), "caseSpike"));
        // Average of 2.33 (7 prior): 3 is under 150%
        Assert.False(Fired(Health([.. prior, Case(30, open: false), Case(1), Case(2), Case(3)]), "caseSpike"));
    }

    [Fact]
    public void Renewal_inside_the_window_without_notice_fires()
    {
        AccountRenewal R(int inDays, bool notice = false, bool expired = false)
            => new() { AccountId = "a1", EndDate = Now.AddDays(inDays).ToString("yyyy-MM-dd"), NoticeServed = notice, Expired = expired };
        Assert.True(Fired(Health(renewals: [R(S.RenewalWindowDays)]), "renewalNoNotice"));
        Assert.False(Fired(Health(renewals: [R(S.RenewalWindowDays + 1)]), "renewalNoNotice"));
        Assert.False(Fired(Health(renewals: [R(30, notice: true)]), "renewalNoNotice"));
        Assert.False(Fired(Health(renewals: [R(30, expired: true)]), "renewalNoNotice"));
        Assert.False(Fired(Health(renewals: [R(-1)]), "renewalNoNotice"));
    }

    [Fact]
    public void Main_contact_inactive_fires_from_the_threshold_day()
    {
        AccountContact C(int daysAgo, string role = ContactRoles.Main, bool lead = false)
            => new() { AccountId = "a1", FullName = "Pat", LastActivityDate = Ago(daysAgo), ContactRole = role, IsLeadContact = lead };
        Assert.False(Fired(Health(contacts: [C(S.InactiveContactDays - 1)]), "inactiveContact"));
        Assert.True(Fired(Health(contacts: [C(S.InactiveContactDays)]), "inactiveContact"));
        // Falls back to the lead contact; a backup contact on its own doesn't count
        Assert.True(Fired(Health(contacts: [C(200, role: "", lead: true)]), "inactiveContact"));
        Assert.False(Fired(Health(contacts: [C(200, role: ContactRoles.Backup)]), "inactiveContact"));
        Assert.False(Fired(Health(contacts: [new AccountContact { AccountId = "a1", ContactRole = ContactRoles.Main }]), "inactiveContact"));
    }

    [Fact]
    public void Currently_hot_alone_is_red_and_repeat_hot_counts_spells_in_the_last_year()
    {
        var h = Health(account: new Account { Id = "a1", IsHotCustomer = true, HotEscalationLevel = "Red" });
        Assert.True(Fired(h, "currentlyHot"));
        Assert.Equal((50, "Red"), (h.Score, h.Rag));

        HotCustomerPeriod P(int? endedDaysAgo) => new() { AccountId = "a1", EndedAt = endedDaysAgo is int d ? Now.AddDays(-d).ToString("o") : null };
        Assert.False(Fired(Health(hot: [P(10)]), "repeatHot"));
        Assert.True(Fired(Health(hot: [P(10), P(365)]), "repeatHot"));
        Assert.False(Fired(Health(hot: [P(10), P(366)]), "repeatHot"));
        Assert.True(Fired(Health(hot: [P(null), P(100)]), "repeatHot"));
    }

    [Fact]
    public void Score_never_drops_below_zero_and_admin_weights_apply()
    {
        var everything = AccountHealthRules.ComputeOne(new Account { Id = "a1", IsHotCustomer = true },
            [Case(40, "P1"), Case(1), Case(2)], [], [], [new() { AccountId = "a1" }, new() { AccountId = "a1" }],
            S with { WeightCurrentlyHot = 100 }, Now);
        Assert.Equal((0, "Red"), (everything.Score, everything.Rag));

        var noHotWeight = AccountHealthRules.ComputeOne(new Account { Id = "a1", IsHotCustomer = true }, [], [], [], [], S with { WeightCurrentlyHot = 0 }, Now);
        Assert.Equal((100, "Green"), (noHotWeight.Score, noHotWeight.Rag));
    }

    [Fact]
    public void Unreadable_or_out_of_range_settings_fall_back_to_defaults()
    {
        Assert.Equal(S, HealthScoreSettings.Parse(null));
        Assert.Equal(S, HealthScoreSettings.Parse("not json"));
        Assert.Equal(S, HealthScoreSettings.Parse("{\"agedCaseDays\":0}"));
        Assert.Equal(14, HealthScoreSettings.Parse("{\"agedCaseDays\":14}").AgedCaseDays);
    }

    [Theory]
    [InlineData("ReadOnly")]
    [InlineData("Support")]
    public async Task Every_role_can_read_health_for_every_account(string role)
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);

        var all = (await client.GetFromJsonAsync<JsonArray>("/api/accounts/health"))!;
        var accounts = (await client.GetFromJsonAsync<JsonArray>("/api/accounts"))!;
        Assert.Equal(accounts.Count, all.Count);
        var first = all[0]!;
        Assert.Contains((string?)first["rag"], new[] { "Green", "Amber", "Red" });
        Assert.Equal(7, first["signals"]!.AsArray().Count);

        var one = (await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{first["accountId"]}/health"))!;
        Assert.Equal((int)first["score"]!, (int)one["score"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/accounts/no-such-account/health")).StatusCode);
    }
}
