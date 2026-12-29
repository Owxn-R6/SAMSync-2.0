using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>The one health score is ORBIT's, shown as ORBIT saved it. Issue #172's warning signs fire exactly at their thresholds and never change it.</summary>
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
        IReadOnlyList<AccountContact>? contacts = null, IReadOnlyList<HotCustomerPeriod>? hot = null, Account? account = null, OrbitTechnicalHealth? orbit = null, int? touchedDaysAgo = 0)
        => AccountHealthRules.ComputeOne(account ?? Acc, cases ?? [], renewals ?? [], contacts ?? [Champion(), DecisionMaker()], hot ?? [], orbit, S, Now,
            touchedDaysAgo is int t ? Ago(t) : null);

    private static AccountContact Champion(int? activeDaysAgo = 0)
        => new() { AccountId = "a1", FullName = "Sam", StakeholderRole = "Champion", LastActivityDate = activeDaysAgo is int d ? Ago(d) : "" };

    private static AccountContact DecisionMaker(int days = 0)
        => new() { AccountId = "a1", FullName = "Dana", StakeholderRole = "Decision maker", LastActivityDate = Ago(days) };

    private static bool Fired(AccountHealth h, string key) => h.Signals.Single(s => s.Key == key).Fired;

    [Fact]
    public void An_account_orbit_has_not_scored_has_no_score_rather_than_a_guess()
    {
        var h = Health();
        Assert.Null(h.Score);
        Assert.Null(h.Rag);
        Assert.Null(h.CheckedAt);
        Assert.All(h.Signals, s => Assert.False(s.Fired));
    }

    [Theory]
    [InlineData(34, "red", "Red")]
    [InlineData(74, "amber", "Amber")]
    [InlineData(92, "green", "Green")]
    // ORBIT's colour is used even where SAMSync might have picked another: nothing is worked out again here
    [InlineData(92, "amber", "Amber")]
    public void The_score_and_colour_are_orbits_whatever_the_warning_signs_say(int score, string band, string rag)
    {
        var orbit = new OrbitTechnicalHealth { Score = score, Band = band, CheckedAt = "2026-12-15T07:00:00Z" };
        var quiet = Health(orbit: orbit);
        var busy = Health([Case(40, "P1"), Case(1), Case(2)], hot: [new() { AccountId = "a1" }, new() { AccountId = "a1" }],
            account: new Account { Id = "a1", IsHotCustomer = true, HotEscalationLevel = "Red" }, orbit: orbit);
        Assert.Equal((score, rag, "2026-12-15T07:00:00Z"), (quiet.Score, quiet.Rag, quiet.CheckedAt));
        Assert.Equal((quiet.Score, quiet.Rag), (busy.Score, busy.Rag));
        Assert.True(busy.Signals.Count(s => s.Fired) >= 4);
    }

    [Theory]
    [InlineData(null, "red")]
    [InlineData(80, "unknown")]
    public void A_score_without_a_colour_or_a_colour_without_a_score_counts_as_not_scored(int? score, string band)
    {
        var h = Health(orbit: new OrbitTechnicalHealth { Score = score, Band = band, CheckedAt = "2026-12-15T07:00:00Z" });
        Assert.Null(h.Score);
        Assert.Null(h.Rag);
    }

    [Fact]
    public void Everyones_scores_are_matched_by_account_id_never_by_name()
    {
        OrbitIndicatorRow Row(string id, string name, int score, string band) => new(name, score, band, null, null, false, null, null, null, null, null, null, null, id);
        var accounts = new[] { new Account { Id = "a1", Name = "Contoso" }, new Account { Id = "a2", Name = "Contoso" }, new Account { Id = "a3", Name = "Northwind" } };
        // a2 was renamed in SAMSync and shares a name with a1: each keeps its own score. Northwind's name matches a row of another account's
        var all = AccountHealthRules.Compute(accounts, [], [], [], [],
            [Row("a1", "Contoso", 81, "green"), Row("A2", "Old Name", 60, "amber"), Row("a9", "Northwind", 5, "red")], S, Now, new Dictionary<string, string>());
        Assert.Equal([(81, "Green"), (60, "Amber"), (null, null)], all.Select(h => (h.Score, h.Rag)));
    }

    [Fact]
    public void Open_p1_or_p2_fires_but_p3_and_closed_ones_do_not()
    {
        Assert.False(Fired(Health([Case(1, "P3"), Case(1, "P1", open: false)]), "highPriorityCases"));
        Assert.True(Fired(Health([Case(1, "P2")]), "highPriorityCases"));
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
    public void Champion_at_risk_fires_with_no_champion_or_only_quiet_ones()
    {
        bool AtRisk(params AccountContact[] c) => Fired(Health(contacts: c), "championAtRisk");
        Assert.True(AtRisk());
        Assert.True(AtRisk(new AccountContact { AccountId = "a1", StakeholderRole = "Decision maker" }));
        Assert.False(AtRisk(Champion(S.ChampionQuietDays - 1)));
        Assert.True(AtRisk(Champion(S.ChampionQuietDays)));
        Assert.False(AtRisk(Champion(200), Champion(1)));
        Assert.False(AtRisk(Champion(null)));
    }

    [Fact]
    public void Decision_maker_at_risk_fires_the_same_way_on_its_own()
    {
        HealthSignal Sign(params AccountContact[] c) => Health(contacts: c).Signals.Single(s => s.Key == "decisionMakerAtRisk");
        Assert.Equal((true, "No decision maker recorded"), (Sign(Champion(1)).Fired, Sign(Champion(1)).Value));
        Assert.False(Sign(DecisionMaker(S.ChampionQuietDays - 1)).Fired);
        Assert.True(Sign(DecisionMaker(S.ChampionQuietDays)).Fired);
        Assert.False(Fired(Health(contacts: [DecisionMaker(1), Champion(1)]), "championAtRisk"));
    }

    [Fact]
    public void Stakeholder_role_and_influence_must_come_from_the_lists()
    {
        var contact = new AccountContact { AccountId = "a1", FullName = "Sam", StakeholderRole = "Champion", Influence = "High" };
        Assert.Null(AccountItemValidation.ValidateContact(contact));
        contact.StakeholderRole = "Boss";
        Assert.NotNull(AccountItemValidation.ValidateContact(contact));
        contact.StakeholderRole = "";
        contact.Influence = "Huge";
        Assert.NotNull(AccountItemValidation.ValidateContact(contact));
    }

    // Issue #726
    [Theory]
    [InlineData("viewer  WITH reports ", null, "Viewer with reports")]
    [InlineData("SystemAdministrator", null, "System Administrator")]
    [InlineData("Owner", "Owner", "Owner")]
    [InlineData("", "", "")]
    public void A_contact_permission_is_normalised_or_kept_as_saved(string sent, string? saved, string expected)
    {
        var contact = new AccountContact { AccountId = "a1", FullName = "Sam", AccountPermission = sent };
        Assert.Null(AccountItemValidation.ValidateContact(contact, saved));
        Assert.Equal(expected, contact.AccountPermission);
    }

    [Theory]
    [InlineData("Owner", null)]
    [InlineData("Owner", "User")]
    [InlineData("", "User")]
    public void A_contact_permission_changed_to_one_not_on_the_list_is_refused(string sent, string? saved)
        => Assert.NotNull(AccountItemValidation.ValidateContact(new AccountContact { AccountId = "a1", FullName = "Sam", AccountPermission = sent }, saved));

    [Fact]
    public void A_renewal_marked_at_risk_or_lost_fires_and_a_recorded_outcome_quiets_the_no_notice_sign()
    {
        AccountRenewal R(string outcome, int inDays = 30) => new() { AccountId = "a1", EndDate = Now.AddDays(inDays).ToString("yyyy-MM-dd"), Outcome = outcome };
        Assert.True(Fired(Health(renewals: [R("At risk")]), "renewalOutcome"));
        Assert.True(Fired(Health(renewals: [R("Lost", -365)]), "renewalOutcome"));
        Assert.False(Fired(Health(renewals: [R("Lost", -366)]), "renewalOutcome"));
        Assert.False(Fired(Health(renewals: [R("Renewed")]), "renewalOutcome"));
        Assert.False(Fired(Health(renewals: [R("Deferred")]), "renewalNoNotice"));
    }

    [Fact]
    public void No_logged_contact_fires_from_the_threshold_day_and_when_nothing_was_ever_logged()
    {
        Assert.False(Fired(Health(touchedDaysAgo: S.NoContactDays - 1), "noRecentContact"));
        Assert.True(Fired(Health(touchedDaysAgo: S.NoContactDays), "noRecentContact"));
        Assert.True(Fired(Health(touchedDaysAgo: null), "noRecentContact"));
    }

    [Fact]
    public void A_falling_orbit_score_fires_from_the_threshold_drop()
    {
        OrbitTechnicalHealth T(int? trend) => new() { Score = 80, Band = "green", Trend = trend };
        Assert.False(Fired(Health(orbit: T(1 - S.ScoreDropPoints)), "scoreFalling"));
        Assert.True(Fired(Health(orbit: T(-S.ScoreDropPoints)), "scoreFalling"));
        Assert.False(Fired(Health(orbit: T(null)), "scoreFalling"));
    }

    [Fact]
    public void The_trend_is_orbits_saved_change_and_only_shows_beside_a_score()
    {
        Assert.Equal(-7, Health(orbit: new() { Score = 60, Band = "amber", Trend = -7 }).Trend);
        Assert.Null(Health(orbit: new() { Score = 60, Band = "amber" }).Trend);
        // No score and colour from ORBIT, so no trend either: a change never shows without the score it belongs to
        Assert.Null(Health(orbit: new() { Score = 60, Band = "unknown", Trend = -7 }).Trend);
    }

    [Fact]
    public void Currently_hot_fires_and_repeat_hot_counts_spells_in_the_last_year()
    {
        Assert.True(Fired(Health(account: new Account { Id = "a1", IsHotCustomer = true, HotEscalationLevel = "Red" }), "currentlyHot"));

        HotCustomerPeriod P(int? endedDaysAgo) => new() { AccountId = "a1", EndedAt = endedDaysAgo is int d ? Now.AddDays(-d).ToString("o") : null };
        Assert.False(Fired(Health(hot: [P(10)]), "repeatHot"));
        Assert.True(Fired(Health(hot: [P(10), P(365)]), "repeatHot"));
        Assert.False(Fired(Health(hot: [P(10), P(366)]), "repeatHot"));
        Assert.True(Fired(Health(hot: [P(null), P(100)]), "repeatHot"));
    }

    [Fact]
    public void Unreadable_or_out_of_range_settings_fall_back_to_defaults()
    {
        Assert.Equal(S, HealthScoreSettings.Parse(null));
        Assert.Equal(S, HealthScoreSettings.Parse("not json"));
        Assert.Equal(S, HealthScoreSettings.Parse("{\"agedCaseDays\":0}"));
        // Points and colour cut-offs saved when SAMSync had its own score are ignored, and the thresholds beside them kept
        Assert.Equal(14, HealthScoreSettings.Parse("{\"agedCaseDays\":14,\"weightAgedCases\":40,\"redBelow\":60,\"amberBelow\":85}").AgedCaseDays);
    }

    [Theory]
    [InlineData("ReadOnly")]
    [InlineData("Support")]
    public async Task Every_role_can_read_health_for_every_account(string role)
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var store = app.Services.GetRequiredService<InMemoryStore>();
        var scored = store.Accounts[0];
        store.OrbitIndicatorRows = [new(scored.Name, 68, "amber", "2026-12-15T07:00:00Z", 2, false, 70, 81.5m, null, null, null, null, null, scored.Id)];
        store.OrbitScoreHistory[scored.Id] = [new("2026-12-14", 66), new("2026-12-15", 68)];
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);

        var all = (await client.GetFromJsonAsync<JsonArray>("/api/accounts/health"))!;
        var accounts = (await client.GetFromJsonAsync<JsonArray>("/api/accounts"))!;
        Assert.Equal(accounts.Count, all.Count);
        var first = all.Single(h => (string?)h!["accountId"] == scored.Id)!;
        Assert.Equal((68, "Amber"), ((int?)first["score"], (string?)first["rag"]));
        Assert.Equal(13, first["signals"]!.AsArray().Count);
        Assert.All(all.Where(h => (string?)h!["accountId"] != scored.Id), h => Assert.Null(h!["score"]));
        // The account page's ORBIT card and its badge can't disagree: both are the same saved score
        var card = (await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{scored.Id}/orbit"))!;
        Assert.Equal((int?)first["score"], (int?)card["technicalHealth"]!["score"]);
        Assert.Equal([66, 68], card["history"]!.AsArray().Select(p => (int)p!["score"]!));

        var one = (await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{first["accountId"]}/health"))!;
        Assert.Equal((int)first["score"]!, (int)one["score"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/accounts/no-such-account/health")).StatusCode);
    }
}
