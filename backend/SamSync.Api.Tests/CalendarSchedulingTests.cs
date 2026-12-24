using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>The calendar's scheduling rules: rule validation, anchor choice, cadence, rule sync and cascaded reschedules.</summary>
public sealed class CalendarSchedulingTests
{
    private const string Actor = "lead@example.test";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Theory]
    [InlineData("", "Healthcheck", "Annual", null, "RenewalDate", 24)]
    [InlineData("Rule", "Party", "Annual", null, "RenewalDate", 24)]
    [InlineData("Rule", "Healthcheck", "Weekly", null, "RenewalDate", 24)]
    [InlineData("Rule", "Healthcheck", "Annual", null, "Birthday", 24)]
    [InlineData("Rule", "Healthcheck", "CustomDays", null, "RenewalDate", 24)]
    [InlineData("Rule", "Healthcheck", "CustomDays", 0, "RenewalDate", 24)]
    [InlineData("Rule", "Healthcheck", "CustomDays", 1826, "RenewalDate", 24)]
    [InlineData("Rule", "Healthcheck", "Annual", null, "RenewalDate", 0)]
    [InlineData("Rule", "Healthcheck", "Annual", null, "RenewalDate", 61)]
    public void Invalid_rules_are_rejected(string name, string eventType, string cadence, int? days, string anchor, int horizon)
    {
        var req = new UpsertCalendarRuleRequest
        {
            Name = name, EventType = eventType, CadenceType = cadence, CustomIntervalDays = days, AnchorSource = anchor, HorizonMonths = horizon
        };
        Assert.Throws<ArgumentException>(() => CalendarScheduleCalculator.ValidateRuleRequest(req));
    }

    [Fact]
    public void A_valid_custom_days_rule_passes()
    {
        CalendarScheduleCalculator.ValidateRuleRequest(new UpsertCalendarRuleRequest
        {
            Name = "Monthly", CadenceType = "CustomDays", CustomIntervalDays = 30, AnchorSource = "Manual", HorizonMonths = 60
        });
    }

    [Theory]
    [InlineData("Quarterly", null, 1, "2027-04-30")]
    [InlineData("Quarterly", null, 2, "2027-07-31")]
    [InlineData("SemiAnnual", null, 1, "2027-07-31")]
    [InlineData("Annual", null, 2, "2029-01-31")]
    [InlineData("CustomDays", 10, 3, "2027-03-02")]
    [InlineData("CustomDays", null, 1, "2027-05-01")] // a missing interval means 90 days
    [InlineData("Quarterly", null, 0, "2027-01-31")]
    public void Cadence_steps_count_from_the_base_date(string cadence, int? days, int index, string expected)
    {
        var actual = CalendarScheduleCalculator.AddCadence(new DateOnly(2027, 1, 31), index, cadence, days);
        Assert.Equal(DateOnly.Parse(expected), actual);
    }

    [Fact]
    public void A_custom_anchor_beats_every_other_source()
    {
        var (anchor, kind) = CalendarScheduleCalculator.ResolveAnchorDate(
            "RenewalDate", new DateOnly(2027, 5, 1), new DateOnly(2027, 9, 1), [(new DateOnly(2027, 3, 1), false)], Today);
        Assert.Equal((new DateOnly(2027, 5, 1), "CustomAnchor"), (anchor!.Value, kind));
    }

    [Fact]
    public void License_end_anchor_takes_the_next_live_licence_then_the_latest_then_the_renewal_date()
    {
        var renewals = new List<(DateOnly, bool)>
        {
            (Today.AddDays(200), false),
            (Today.AddDays(50), false),
            (Today.AddDays(30), true), // expired, so skipped as "upcoming"
            (Today.AddDays(-400), false)
        };
        Assert.Equal((Today.AddDays(50), "LicenseEndDate"), Resolve("LicenseEndDate", renewals, Today.AddDays(10)));

        var pastOnly = new List<(DateOnly, bool)> { (Today.AddDays(-400), false), (Today.AddDays(-30), true) };
        Assert.Equal((Today.AddDays(-30), "LicenseEndDate"), Resolve("LicenseEndDate", pastOnly, Today.AddDays(10)));

        Assert.Equal((Today.AddDays(10), "RenewalDate"), Resolve("LicenseEndDate", [], Today.AddDays(10)));
        Assert.Equal(((DateOnly?)null, (string?)null), Resolve("LicenseEndDate", [], null));
    }

    [Fact]
    public void Renewal_date_anchor_falls_back_to_licences_and_manual_needs_a_custom_anchor()
    {
        var renewals = new List<(DateOnly, bool)> { (Today.AddDays(50), false) };
        Assert.Equal((Today.AddDays(10), "RenewalDate"), Resolve("RenewalDate", renewals, Today.AddDays(10)));
        Assert.Equal((Today.AddDays(50), "LicenseEndDate"), Resolve("RenewalDate", renewals, null));
        Assert.Equal(((DateOnly?)null, (string?)null), Resolve("Manual", renewals, Today.AddDays(10)));
    }

    [Fact]
    public void Occurrences_apply_offset_and_stagger_and_keep_their_index_inside_the_window()
    {
        var anchor = new DateOnly(2027, 1, 1);
        var dates = CalendarScheduleCalculator.ComputeOccurrenceDates(
            anchor, isCustomAnchor: false, ruleOffsetDays: -10, staggerOffsetDays: 3, "Quarterly", null,
            windowStart: new DateOnly(2027, 3, 1), windowEnd: new DateOnly(2027, 12, 31));

        // base = 2027-01-01 - 10 + 3 = 2026-12-25; index 0 is before the window.
        Assert.Equal(
            [(1, new DateOnly(2027, 3, 25)), (2, new DateOnly(2027, 6, 25)), (3, new DateOnly(2027, 9, 25)), (4, new DateOnly(2027, 12, 25))],
            dates);
    }

    [Fact]
    public void A_custom_anchor_ignores_the_rule_offset_but_keeps_the_stagger()
    {
        var dates = CalendarScheduleCalculator.ComputeOccurrenceDates(
            new DateOnly(2027, 1, 1), isCustomAnchor: true, ruleOffsetDays: -60, staggerOffsetDays: 2, "Annual", null,
            new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31));
        Assert.Equal([(0, new DateOnly(2027, 1, 3))], dates);
    }

    [Fact]
    public void An_old_anchor_with_a_short_interval_still_reaches_the_window()
    {
        // Bug fix: the loop stopped after 240 steps, so a weekly rule anchored 5 years back produced nothing.
        var dates = CalendarScheduleCalculator.ComputeOccurrenceDates(
            Today.AddYears(-5), isCustomAnchor: true, 0, 0, "CustomDays", 7, Today, Today.AddMonths(3));
        Assert.NotEmpty(dates);
        Assert.All(dates, d => Assert.InRange(d.Date, Today, Today.AddMonths(3)));
    }

    [Fact]
    public void Occurrences_stop_at_240()
    {
        var dates = CalendarScheduleCalculator.ComputeOccurrenceDates(
            Today, isCustomAnchor: true, 0, 0, "CustomDays", 1, Today, Today.AddMonths(60));
        Assert.Equal(240, dates.Count);
    }

    [Fact]
    public async Task Sync_plans_each_account_skips_omitted_ones_and_keeps_completed_occurrences()
    {
        await using var db = NewDb();
        var (planned, omitted, noAnchor) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        db.Accounts.AddRange(
            new SharedAccount { Id = planned, Name = "Contoso", IsActive = true },
            new SharedAccount { Id = omitted, Name = "Fabrikam", IsActive = true },
            new SharedAccount { Id = noAnchor, Name = "Northwind", IsActive = true });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = planned, NextRenewalDate = Today.AddDays(100) });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = omitted, NextRenewalDate = Today.AddDays(100) });
        await db.SaveChangesAsync();

        var service = new PostgresCalendarService(db);
        var rule = await service.CreateRuleAsync(new UpsertCalendarRuleRequest
        {
            Name = "Healthcheck", CadenceType = "Annual", AnchorSource = "RenewalDate", OffsetDays = -60, HorizonMonths = 24, AutoGenerate = false
        }, Actor);
        var ruleId = Guid.Parse(rule.Rule.Id);
        await service.UpdateRuleAccountSettingAsync(ruleId, omitted.ToString(), new UpdateRuleAccountSettingRequest { IsOmitted = true }, Actor);

        var result = await service.SyncRuleEventsAsync(ruleId, Actor);

        Assert.NotNull(result);
        Assert.Equal((1, 1, 1), (result.ActiveAccountsCount, result.OmittedAccountsCount, result.MissingAnchorCount));
        var events = await db.CalendarEvents.Where(e => e.RuleId == ruleId).OrderBy(e => e.ScheduledDate).ToListAsync();
        Assert.Equal(result.GeneratedCount, events.Count);
        Assert.All(events, e => Assert.Equal(planned, e.AccountId));
        Assert.Equal(Today.AddDays(40), events[0].ScheduledDate);
        Assert.Equal("Healthcheck — Contoso", events[0].Title);

        // A completed occurrence survives a re-sync and is not planned again.
        events[0].Status = "Completed";
        await db.SaveChangesAsync();
        await service.SyncRuleEventsAsync(ruleId, Actor);
        var after = await db.CalendarEvents.Where(e => e.RuleId == ruleId).ToListAsync();
        Assert.Single(after, e => e.OccurrenceIndex == events[0].OccurrenceIndex);
        Assert.Equal(events.Count, after.Count);
    }

    [Fact]
    public void Reviews_are_planned_before_the_licence_ends_too()
    {
        // Bug fix: with 11 months left the first QBR was two weeks before the end, and none came before it
        var dates = CalendarScheduleCalculator.ComputeOccurrenceDates(
            new DateOnly(2027, 12, 1), isCustomAnchor: false, -14, 0, "Quarterly", null, new DateOnly(2027, 1, 10), new DateOnly(2028, 3, 1));
        Assert.Equal(
            [(-3, new DateOnly(2027, 2, 17)), (-2, new DateOnly(2027, 5, 17)), (-1, new DateOnly(2027, 8, 17)), (0, new DateOnly(2027, 11, 17)), (1, new DateOnly(2028, 2, 17))],
            dates);
    }

    [Fact]
    public void A_deal_ending_after_the_window_still_has_reviews_inside_it()
    {
        var dates = CalendarScheduleCalculator.ComputeOccurrenceDates(
            Today.AddYears(4), isCustomAnchor: false, 0, 0, "Quarterly", null, Today, Today.AddMonths(24));
        Assert.InRange(dates.Count, 8, 9);
        Assert.All(dates, d => Assert.InRange(d.Date, Today, Today.AddMonths(24)));
        Assert.Equal(dates.Select(d => d.Date).Order(), dates.Select(d => d.Date));
    }

    [Theory]
    [InlineData("2027-11-17", true)]
    [InlineData("2027-12-20", true)] // moved by a month: still that quarter's
    [InlineData("2027-08-17", false)]
    [InlineData("2026-11-17", false)] // the same quarter, a year before
    public void A_meeting_is_matched_by_its_date(string held, bool same) =>
        Assert.Equal(same, CalendarScheduleCalculator.IsAlreadyThere(new DateOnly(2027, 11, 17), [DateOnly.Parse(held)], "Quarterly", null));

    [Fact]
    public async Task A_customer_who_renews_still_has_reviews_in_their_new_year()
    {
        // Bug fix: the numbers start again from the new end date, so last year's number 0 blocked this year's, and the quarters before it were never made
        await using var db = NewDb();
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
        var old = new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = accountId, StartDate = Today.AddDays(-355), EndDate = Today.AddDays(10) };
        db.AccountRenewals.Add(old);
        await db.SaveChangesAsync();
        var service = new PostgresCalendarService(db);
        var rule = await service.CreateRuleAsync(new UpsertCalendarRuleRequest
        {
            Name = "QBR", EventType = "QBR", CadenceType = "Quarterly", AnchorSource = "LicenseEndDate", OffsetDays = -14, HorizonMonths = 24
        }, Actor);
        var ruleId = Guid.Parse(rule.Rule.Id);
        var first = await db.CalendarEvents.Where(e => e.RuleId == ruleId).OrderBy(e => e.ScheduledDate).FirstAsync();
        Assert.Equal(Today.AddDays(-4), first.ScheduledDate);
        first.Status = "Completed";
        old.IsExpired = true;
        db.AccountRenewals.Add(new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = accountId, StartDate = Today.AddDays(11), EndDate = Today.AddDays(10).AddYears(1) });
        await db.SaveChangesAsync();

        await service.SyncRuleEventsAsync(ruleId, Actor);
        await service.SyncRuleEventsAsync(ruleId, Actor); // twice changes nothing

        var after = await db.CalendarEvents.Where(e => e.RuleId == ruleId).OrderBy(e => e.ScheduledDate).ToListAsync();
        Assert.Equal("Completed", after[0].Status);
        Assert.All(after.Skip(1), e => Assert.Equal("Planned", e.Status));
        var gaps = after.Zip(after.Skip(1), (a, b) => b.ScheduledDate.DayNumber - a.ScheduledDate.DayNumber).ToList();
        Assert.All(gaps, g => Assert.InRange(g, 80, 100));
    }

    [Fact]
    public async Task Counting_back_never_invents_a_missed_meeting()
    {
        await using var db = NewDb();
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
        // A year before this renewal's date is 10 days ago
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId, NextRenewalDate = Today.AddDays(-10).AddYears(1) });
        await db.SaveChangesAsync();
        await new PostgresCalendarService(db).CreateRuleAsync(new UpsertCalendarRuleRequest
        {
            Name = "Healthcheck", CadenceType = "Annual", AnchorSource = "RenewalDate", HorizonMonths = 24
        }, Actor);
        Assert.All(await db.CalendarEvents.ToListAsync(), e => Assert.True(e.ScheduledDate >= Today));
    }

    [Fact]
    public async Task Moving_a_planned_event_cascades_to_later_ones_and_pins_the_anchor()
    {
        await using var db = NewDb();
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId, NextRenewalDate = Today.AddDays(30) });
        await db.SaveChangesAsync();

        var service = new PostgresCalendarService(db);
        var rule = await service.CreateRuleAsync(new UpsertCalendarRuleRequest
        {
            Name = "QBR", EventType = "QBR", CadenceType = "Quarterly", AnchorSource = "RenewalDate", HorizonMonths = 12
        }, Actor);
        var ruleId = Guid.Parse(rule.Rule.Id);
        var events = await db.CalendarEvents.Where(e => e.RuleId == ruleId).OrderBy(e => e.ScheduledDate).ToListAsync();
        Assert.True(events.Count >= 3);
        var newDate = events[0].ScheduledDate.AddDays(7);
        var laterDates = events.Skip(1).Select(e => e.ScheduledDate).ToList();

        var moved = await service.UpdateEventAsync(events[0].Id, new UpdateCalendarEventRequest
        {
            ScheduledDate = newDate.ToString("yyyy-MM-dd")
        }, Actor);

        Assert.NotNull(moved);
        Assert.Equal((7, events.Count - 1), (moved.DeltaDays, moved.CascadedCount));
        db.ChangeTracker.Clear();
        var shifted = await db.CalendarEvents.Where(e => e.RuleId == ruleId).OrderBy(e => e.ScheduledDate).Skip(1).Select(e => e.ScheduledDate).ToListAsync();
        Assert.Equal(laterDates.Select(d => d.AddDays(7)), shifted);
        var setting = await db.CalendarRuleAccountSettings.SingleAsync(s => s.RuleId == ruleId && s.AccountId == accountId);
        Assert.Equal(newDate, setting.CustomAnchorDate);
    }

    private static (DateOnly?, string?) Resolve(string source, List<(DateOnly, bool)> renewals, DateOnly? accountRenewal) =>
        CalendarScheduleCalculator.ResolveAnchorDate(source, null, accountRenewal, renewals, Today);

    private static PlatformDbContext NewDb() => new(new DbContextOptionsBuilder<PlatformDbContext>()
        .UseInMemoryDatabase($"calendar-{Guid.NewGuid():N}")
        .Options);
}
