using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #30: app events are written with the change, and event rules run for them once, without feeding themselves.</summary>
public sealed class AppEventTests
{
    private const string NotifyCritical = """[{"type":"notify","title":"{{caseNumber}} for {{customer}}","message":"Owner {{owner}}"}]""";
    private const string OnlyCritical = """{"filter":{"field":"priority","operator":"eq","value":"1 - Critical"}}""";

    private static PlatformAutomationRule EventRule(string eventType, string conditions = "{}", string actions = NotifyCritical) => new()
    {
        Id = Guid.NewGuid(), Name = $"On {eventType}", TriggerType = AppEvents.Trigger, TriggerEventType = eventType,
        ConditionsJson = conditions, ActionsJson = actions, IsEnabled = true
    };

    [Fact]
    public async Task A_save_writes_the_events_its_changes_raise_and_bookkeeping_raises_none()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var account = Guid.NewGuid();
        var c = new SharedCase { Id = Guid.NewGuid(), AccountId = account, CaseNumber = "CS001", State = "Open", Priority = "3 - Moderate" };
        var profile = new SamAccountProfile { AccountId = account };
        var doc = new SamDocumentEntity { Id = Guid.NewGuid(), AccountId = account, DocumentName = "Healthcheck" };
        db.Cases.Add(c);
        db.AccountProfiles.Add(profile);
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        Assert.Equal([AppEvents.CaseCreated], await Types());

        c.UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(1);
        c.ServicenowUpdatedAt = DateTimeOffset.UtcNow;
        c.Priority = "3 - Moderate";
        await db.SaveChangesAsync();
        Assert.Single(await Types());

        c.State = "Closed";
        profile.IsHotCustomer = true;
        doc.ReviewStatus = "Approved";
        db.TimelineNotes.Add(new SharedTimelineNote { Id = Guid.NewGuid(), EntityType = "Case", EntityId = c.Id, Body = "Called them" });
        db.AutomationRuleId = Guid.NewGuid();
        db.AutomationDepth = 2;
        await db.SaveChangesAsync();
        var raised = await db.AppEvents.AsNoTracking().Where(e => e.CausedByRuleId != null).ToListAsync();
        Assert.Equal(
            new[] { AppEvents.CaseClosed, AppEvents.CaseUpdated, AppEvents.CustomerHot, AppEvents.DocumentSigned, AppEvents.NoteAdded },
            raised.Select(e => e.EventType).Order().ToArray());
        Assert.All(raised, e => Assert.Equal((db.AutomationRuleId, 2), (e.CausedByRuleId, e.Depth)));
        Assert.Contains("\"changed\":\"State\"", raised.Single(e => e.EventType == AppEvents.CaseUpdated).PayloadJson);

        async Task<List<string>> Types() => await db.AppEvents.AsNoTracking().Select(e => e.EventType).ToListAsync();
    }

    [Fact]
    public async Task A_matching_event_runs_the_rule_once_with_the_record_filled_in()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Owner", Email = "owner@example.test" };
        var rule = EventRule(AppEvents.CaseCreated, OnlyCritical);
        db.AddRange(account, owner, rule);
        db.Cases.AddRange(
            new SharedCase { Id = Guid.NewGuid(), AccountId = account.Id, AssignedUserId = owner.Id, CaseNumber = "CS100", Priority = "1 - Critical" },
            new SharedCase { Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = "CS101", Priority = "4 - Low" });
        await db.SaveChangesAsync();

        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        await worker.DispatchAppEventsAsync(CancellationToken.None);
        await worker.DispatchAppEventsAsync(CancellationToken.None);

        var sent = Assert.Single(await db.OutboxEvents.AsNoTracking().ToListAsync());
        Assert.Contains("CS100 for Contoso", sent.PayloadJson);
        Assert.Contains("Owner Sam Owner", sent.PayloadJson);
        var run = Assert.Single(await db.AutomationJobRuns.AsNoTracking().Where(r => r.RuleId == rule.Id).ToListAsync());
        Assert.Equal((AppEvents.Trigger, "Succeeded"), (run.TriggerSource, run.Status));
        Assert.Equal(0, await db.AppEvents.CountAsync(e => e.ProcessedAt == null));
    }

    [Fact]
    public async Task An_event_rule_changes_the_case_it_fired_for_and_its_own_change_does_not_start_it_again()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var c = new SharedCase { Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = "CS300", State = "Open", Priority = "P3" };
        var rule = EventRule(AppEvents.CaseUpdated, actions: """[{"type":"set_field","field":"priority","value":"P1"},{"type":"add_note","body":"Raised by a rule"}]""");
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, null, eventType: AppEvents.CaseUpdated));
        db.AddRange(account, c, rule);
        await db.SaveChangesAsync();
        c.State = "Awaiting Customer";
        await db.SaveChangesAsync();

        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        await worker.DispatchAppEventsAsync(CancellationToken.None);
        await worker.DispatchAppEventsAsync(CancellationToken.None);

        Assert.Equal("P1", (await db.Cases.AsNoTracking().SingleAsync()).Priority);
        Assert.Equal("Raised by a rule", (await db.TimelineNotes.AsNoTracking().SingleAsync(n => n.EntityId == c.Id)).Body);
        Assert.Equal("Succeeded", Assert.Single(await db.AutomationJobRuns.AsNoTracking().Where(r => r.RuleId == rule.Id).ToListAsync()).Status);
        var own = await db.AppEvents.AsNoTracking().SingleAsync(e => e.EventType == AppEvents.CaseUpdated && e.CausedByRuleId == rule.Id);
        Assert.Equal(1, own.Depth);
    }

    [Fact]
    public async Task A_rule_never_runs_for_its_own_changes_and_chains_stop()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var rule = EventRule(AppEvents.NoteAdded);
        var other = EventRule(AppEvents.NoteAdded);
        db.AutomationRules.AddRange(rule, other);
        var values = new Dictionary<string, object?> { ["about"] = "Account", ["text"] = "x" };
        db.AppEvents.AddRange(
            AppEventCapture.New(AppEvents.NoteAdded, Guid.NewGuid(), values, causedByRuleId: rule.Id, depth: 1),
            AppEventCapture.New(AppEvents.NoteAdded, Guid.NewGuid(), values, causedByRuleId: other.Id, depth: AppEvents.MaxDepth));
        await db.SaveChangesAsync();

        await ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider).DispatchAppEventsAsync(CancellationToken.None);

        Assert.Equal(0, await db.AutomationJobRuns.CountAsync(r => r.RuleId == rule.Id));
        var run = Assert.Single(await db.AutomationJobRuns.AsNoTracking().ToListAsync());
        Assert.Equal(other.Id, run.RuleId);
    }

    [Fact]
    public async Task Over_the_hourly_limit_events_are_skipped_and_the_skip_is_recorded_once()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var rule = EventRule(AppEvents.NoteAdded);
        rule.MaxRunsPerHour = 3;
        db.AutomationRules.Add(rule);
        db.AutomationJobRuns.AddRange(Enumerable.Range(0, 3).Select(_ => new PlatformAutomationJobRun
        {
            Id = Guid.NewGuid(), RuleId = rule.Id, TriggerSource = AppEvents.Trigger, Status = "Succeeded", StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5)
        }));
        db.TimelineNotes.AddRange(new SharedTimelineNote { Id = Guid.NewGuid(), Body = "a" }, new SharedTimelineNote { Id = Guid.NewGuid(), Body = "b" });
        await db.SaveChangesAsync();

        await ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider).DispatchAppEventsAsync(CancellationToken.None);

        Assert.Equal(0, await db.OutboxEvents.CountAsync());
        var skipped = Assert.Single(await db.AutomationJobRuns.AsNoTracking().Where(r => r.Status == RuleRunLimit.Skipped).ToListAsync());
        Assert.Contains("Ran 3 times", skipped.SummaryJson);
        Assert.Equal(4, await db.AutomationJobRuns.CountAsync());
    }

    [Fact]
    public async Task Time_events_are_raised_once_and_only_for_events_a_rule_listens_to()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var today = new DateOnly(2027, 1, 10);
        var renewal = new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), EndDate = today.AddDays(20) };
        db.AccountRenewals.AddRange(renewal,
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), EndDate = today.AddDays(200) },
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), EndDate = today.AddDays(-3) });
        db.ConsultancyTasks.Add(new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Late", BookedAt = new DateTimeOffset(2027, 1, 5, 9, 0, 0, TimeSpan.Zero) });
        await db.SaveChangesAsync();

        var listened = new HashSet<string> { AppEvents.RenewalDue, AppEvents.TaskOverdue };
        Assert.Equal(2, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today, CancellationToken.None));
        Assert.Equal(0, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today.AddDays(1), CancellationToken.None));

        var due = await db.AppEvents.AsNoTracking().SingleAsync(e => e.EventType == AppEvents.RenewalDue);
        Assert.Equal((renewal.Id, $"{renewal.EndDate:yyyy-MM-dd}/30"), (due.EntityId, due.DedupeKey));
        Assert.Contains("\"daysLeft\":20", due.PayloadJson);
        Assert.Contains("\"daysOverdue\":5", (await db.AppEvents.AsNoTracking().SingleAsync(e => e.EventType == AppEvents.TaskOverdue)).PayloadJson);
        // The next milestone is a new event
        Assert.Equal(1, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today.AddDays(7), CancellationToken.None));
    }

    internal static OrbitAccountMetricDaily OrbitReading(Guid account, DateOnly day, string band, int score, int? trend = null) => new()
    {
        Id = Guid.NewGuid(), AccountId = account, MetricDate = day, SourcePlatform = "SnowAtlas",
        HealthJson = $$"""{"band":"{{band}}","score":{{score}}{{(trend is int t ? $",\"trend\":{t}" : "")}}}"""
    };

    // Issue #545
    [Fact]
    public async Task An_ORBIT_band_change_or_score_fall_raises_one_event_per_reading_and_a_rule_can_act_on_big_falls_only()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);   // the worker below scans from the real date
        var fell = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var steady = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        var old = new SharedAccount { Id = Guid.NewGuid(), Name = "Northwind" };
        var rule = EventRule(AppEvents.OrbitHealthChanged, """{"filter":{"field":"scoreChange","operator":"lte","value":-10}}""",
            """[{"type":"notify","title":"{{customer}} went {{oldBand}} to {{newBand}}","message":"Score {{newScore}}, trend {{trend}}"}]""");
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, null, eventType: AppEvents.OrbitHealthChanged));
        db.AddRange(fell, steady, old, rule);
        await db.SaveChangesAsync();
        await using var orbit = OrbitDbContext.On(db);
        orbit.AccountMetricsDaily.AddRange(
            OrbitReading(fell.Id, today.AddDays(-3), "green", 82), OrbitReading(fell.Id, today, "amber", 68, trend: -14),
            OrbitReading(steady.Id, today.AddDays(-1), "green", 80), OrbitReading(steady.Id, today, "green", 81),
            // A change ORBIT saved days ago is not raised by a first scan
            OrbitReading(old.Id, today.AddDays(-9), "green", 90), OrbitReading(old.Id, today.AddDays(-5), "red", 30));
        await orbit.SaveChangesAsync();

        var listened = new HashSet<string> { AppEvents.OrbitHealthChanged };
        Assert.Equal(0, await AppEventRecords.RaiseTimeEventsAsync(db, new HashSet<string> { AppEvents.RenewalDue }, today, CancellationToken.None));
        Assert.Equal(1, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today, CancellationToken.None));
        Assert.Equal(0, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today.AddDays(1), CancellationToken.None));
        var evt = await db.AppEvents.AsNoTracking().SingleAsync();
        Assert.Equal((fell.Id, (Guid?)fell.Id, $"{today:yyyy-MM-dd}/amber/68"), (evt.EntityId, evt.AccountId, evt.DedupeKey));
        Assert.Contains("\"bandChanged\":true", evt.PayloadJson);
        Assert.Contains("\"scoreChange\":-14", evt.PayloadJson);

        // A small fall in the same band is raised too; the rule's own condition leaves it
        orbit.AccountMetricsDaily.Add(OrbitReading(steady.Id, today.AddDays(1), "green", 79));
        await orbit.SaveChangesAsync();
        Assert.Equal(1, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today.AddDays(1), CancellationToken.None));

        await ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider).DispatchAppEventsAsync(CancellationToken.None);
        var sent = Assert.Single(await db.OutboxEvents.AsNoTracking().ToListAsync());
        Assert.Contains("Contoso went green to amber", sent.PayloadJson);
        Assert.Contains("Score 68, trend -14", sent.PayloadJson);

        var record = await AppEventRecords.ForRecordAsync(db, AppEvents.OrbitHealthChanged, steady.Id.ToString(), CancellationToken.None);
        Assert.Equal(("account", (string?)"Fabrikam", (double?)-2.0), (record!.Entity, record.Values["customer"] as string, record.Values["scoreChange"] as double?));
        Assert.Null(await AppEventRecords.ForRecordAsync(db, AppEvents.OrbitHealthChanged, Guid.NewGuid().ToString(), CancellationToken.None));
    }

    [Fact]
    public async Task A_rule_can_be_tried_and_run_for_one_record()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        var low = new SharedCase { Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = "CS200", Priority = "4 - Low" };
        var critical = new SharedCase { Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = "CS201", Priority = "1 - Critical" };
        var rule = EventRule(AppEvents.CaseUpdated, OnlyCritical);
        db.AddRange(account, low, critical, rule);
        await db.SaveChangesAsync();

        Assert.Null(await AppEventRecords.ForRecordAsync(db, AppEvents.CaseUpdated, "CS999", CancellationToken.None));
        var lowRecord = await AppEventRecords.ForRecordAsync(db, AppEvents.CaseUpdated, "CS200", CancellationToken.None);
        Assert.Equal("conditions", Assert.Single(await RulePreview.RunAsync(db, rule, CancellationToken.None, record: lowRecord)).Action);

        var record = await AppEventRecords.ForRecordAsync(db, AppEvents.CaseUpdated, critical.Id.ToString(), CancellationToken.None);
        var step = Assert.Single(await RulePreview.RunAsync(db, rule, CancellationToken.None, record: record));
        Assert.Contains("CS201 for Fabrikam", step.Summary);
        Assert.Equal(0, await db.OutboxEvents.CountAsync());

        var run = await ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider).RunRuleAsync(rule.Id, "Manual", CancellationToken.None, record);
        Assert.Equal("Succeeded", run.Status);
        Assert.Contains("CS201 for Fabrikam", (await db.OutboxEvents.AsNoTracking().SingleAsync()).PayloadJson);
    }

    [Theory]
    [InlineData("case.created", OnlyCritical, NotifyCritical, null)]
    [InlineData("nothing.happened", "{}", NotifyCritical, "Choose which event starts the rule.")]
    [InlineData("case.created", "{}", """[{"type":"mark_expired_renewals"}]""", "That action works on all records at once, so an event cannot start it.")]
    [InlineData("renewal.due", OnlyCritical, NotifyCritical, "'priority' is not a field this action can filter on.")]
    [InlineData("case.created", """{"onlyChargeable":true}""", NotifyCritical, "'onlyChargeable' is not a condition the engine knows, or its value is wrong.")]
    public void Event_rules_are_checked_against_their_event(string eventType, string conditions, string actions, string? error)
        => Assert.Equal(error, RuleValidation.Validate("Rule", conditions, actions, null, eventType: eventType));
}
