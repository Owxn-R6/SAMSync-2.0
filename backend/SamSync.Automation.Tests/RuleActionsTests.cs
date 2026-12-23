using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #292: the in-app "Then" actions on the record a rule fired for.</summary>
public sealed class RuleActionsTests
{
    private static readonly Guid AccountId = Guid.NewGuid(), CaseId = Guid.NewGuid(), OwnerId = Guid.NewGuid(), RetiredId = Guid.NewGuid();

    private static async Task<AutomationTestHostFactory> SeededAsync()
    {
        var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.Users.Add(new SharedUser { Id = OwnerId, FullName = "Sam Owner", Email = "owner@example.test" });
        db.Accounts.AddRange(new SharedAccount { Id = AccountId, Name = "Contoso" },
            new SharedAccount { Id = RetiredId, Name = "Gone Ltd", RetiredAt = DateTimeOffset.UtcNow });
        db.Cases.Add(new SharedCase { Id = CaseId, AccountId = AccountId, CaseNumber = "CS001", Priority = "P3", AssignedUserId = OwnerId });
        await db.SaveChangesAsync();
        return factory;
    }

    private static readonly RuleRecord CaseRecord = new(AppEvents.CaseUpdated, CaseId, AccountId, new Dictionary<string, object?>());

    private static PlatformAutomationRule Rule(string actions) => new() { Id = Guid.NewGuid(), Name = "Rule", ActionsJson = actions };

    [Fact]
    public async Task Record_actions_write_through_the_app_rules_and_are_tagged_as_made_by_the_rule()
    {
        await using var factory = await SeededAsync();
        var rule = Rule($$"""
            [{"type":"set_field","field":"state","value":"Resolved"},
             {"type":"create_task","title":"Call the customer"},
             {"type":"add_note","body":"Checked by a rule"},
             {"type":"flag_hot","reason":"Too many P1s"},
             {"type":"escalate","reason":"Stuck"},
             {"type":"notify","audience":"owner","title":"Look"}]
            """);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        var (_, notified) = await ScheduledAutomationWorker.ExecuteCustomActionsAsync(
            rule, Guid.NewGuid(), db, scope.ServiceProvider.GetRequiredService<IMessageBus>(), CancellationToken.None, CaseRecord);

        Assert.True(notified);
        var c = await db.Cases.AsNoTracking().SingleAsync();
        Assert.Equal("Resolved", c.State);
        Assert.False(c.IsActive);
        Assert.NotNull(c.ResolvedAt);
        Assert.Null(c.UpdatedByUserId);
        var task = await db.ConsultancyTasks.SingleAsync();
        Assert.Equal("Call the customer: Contoso case CS001", task.TaskName);
        Assert.Equal(OwnerId, task.AssignedUserId);
        var note = await db.TimelineNotes.SingleAsync();
        Assert.Equal(("Case", CaseId, "automation"), (note.EntityType, note.EntityId, note.SourceApp));
        Assert.True((await db.AccountProfiles.SingleAsync()).IsHotCustomer);
        Assert.Equal("Too many P1s", (await db.HotCustomerPeriods.SingleAsync()).Reason);

        var audits = await db.AuditLogs.ToListAsync();
        Assert.Equal(["CaseUpdated", "EscalationLeadNotified", "HotCustomerActivated", "NoteAdded", "TaskCreated"], audits.Select(a => a.Action).Order());
        Assert.All(audits, a =>
        {
            Assert.Equal(RuleActions.Source, a.SourceApp);
            Assert.Null(a.ActorUserId);
            Assert.Equal(rule.Id, JsonDocument.Parse(a.DiffJson).RootElement.GetProperty("ruleId").GetGuid());
        });
        // The escalation shows in the Leads' list, and the owner got the notification
        Assert.Equal(CaseId, audits.Single(a => a.Action == Escalations.LeadNotified).EntityId);
        var events = await db.OutboxEvents.Select(e => e.PayloadJson).ToListAsync();
        Assert.Contains(events, p => p.Contains(OwnerId.ToString()) && p.Contains(rule.Id.ToString()));
    }

    [Fact]
    public async Task Dry_run_says_what_each_action_would_do_and_changes_nothing()
    {
        await using var factory = await SeededAsync();
        var rule = Rule("""
            [{"type":"set_field","field":"priority","value":"P1"},{"type":"set_field","field":"priority","value":"P3"},
             {"type":"create_task","title":"Call"},{"type":"flag_hot"},{"type":"notify","audience":"owner"}]
            """);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        var steps = await RulePreview.RunAsync(db, rule, CancellationToken.None, CaseRecord);

        Assert.Equal([
            "Would set priority on Contoso case CS001 from 'P3' to 'P1'.",
            "Nothing to do: Contoso case CS001 already has priority P3.",
            "Would create the task 'Call: Contoso case CS001' for Sam Owner.",
            "Would make Contoso HOT: Flagged by the rule 'Rule'.",
            "Would notify Sam Owner: Rule"], steps.Select(s => s.Summary));
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(0, await db.AuditLogs.CountAsync());
        Assert.Equal(0, await db.OutboxEvents.CountAsync());

        // No record to try it on (a test run from the builder): described, still nothing changed
        var generic = await RulePreview.RunAsync(db, Rule("""[{"type":"add_note","body":"Hi"}]"""), CancellationToken.None);
        Assert.Equal("Would add a note to the record that starts the rule: Hi", Assert.Single(generic).Summary);
    }

    [Fact]
    public async Task Rules_leave_retired_customers_and_unlisted_values_alone()
    {
        await using var factory = await SeededAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

        var hot = Rule("""[{"type":"flag_hot"}]""");
        var (retired, _) = await RuleActions.RunAsync(db, bus, hot, JsonDocument.Parse(hot.ActionsJson).RootElement[0], new RuleRecord(AppEvents.CustomerHot, RetiredId, RetiredId, new Dictionary<string, object?>()), false, CancellationToken.None);
        Assert.Equal("Skipped: the record no longer exists.", retired);

        // Saved JSON that skipped validation still cannot set a field off the allow-list
        var sneaky = JsonDocument.Parse("""{"type":"set_field","field":"caseSource","value":"Internal"}""").RootElement;
        var (refused, _) = await RuleActions.RunAsync(db, bus, hot, sneaky, CaseRecord, false, CancellationToken.None);
        Assert.StartsWith("Skipped:", refused);
        Assert.Equal(0, await db.AuditLogs.CountAsync());
        Assert.Equal(0, await db.AccountProfiles.CountAsync());
    }

    [Theory]
    [InlineData("""[{"type":"add_note","body":"x"}]""", false)]
    [InlineData("""[{"type":"notify","audience":"owner"}]""", false)]
    [InlineData("""[{"type":"set_field","field":"caseSource","value":"x"}]""", true)]
    [InlineData("""[{"type":"set_field","field":"priority","value":"P9"}]""", true)]
    [InlineData("""[{"type":"set_field","field":"assignedUserId","value":"bob"}]""", true)]
    [InlineData("""[{"type":"create_task"}]""", true)]
    [InlineData("""[{"type":"create_task","title":"x","assignTo":"bob"}]""", true)]
    [InlineData("""[{"type":"add_note","body":""}]""", true)]
    [InlineData("""[{"type":"notify","audience":"user"}]""", true)]
    public void Validation_refuses_record_actions_without_a_record_and_values_off_the_list(string actions, bool hasRecord)
        => Assert.NotNull(RuleValidation.Validate("Rule", "{}", actions, null, eventType: hasRecord ? AppEvents.CaseUpdated : null));

    [Fact]
    public void Validation_accepts_record_actions_on_an_event_rule()
        => Assert.Null(RuleValidation.Validate("Rule", "{}", $$"""
            [{"type":"set_field","field":"assignedUserId","value":"{{Guid.NewGuid()}}"},{"type":"set_field","field":"state","value":"Awaiting Customer"},
             {"type":"create_task","title":"x","assignTo":"owner"},{"type":"add_note","body":"x"},{"type":"escalate"},{"type":"flag_hot","reason":"x"},
             {"type":"notify","audience":"owner"},{"type":"notify","audience":"user","userId":"{{Guid.NewGuid()}}"}]
            """, null, eventType: AppEvents.CaseUpdated));
}
