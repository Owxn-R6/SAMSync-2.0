using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #292: schedules, conditions, validation and the test run behind the rule builder.</summary>
public sealed class RuleBuilderTests
{
    private static DateTimeOffset Utc(string s) => DateTimeOffset.Parse(s + "Z");

    [Fact]
    public void Cron_is_read_in_uk_time()
    {
        var daily = CronSchedule.TryParse("30 9 * * *")!;
        // Summer: 09:30 in London is 08:30 UTC
        Assert.True(daily.IsDue(Utc("2026-06-01T08:00:00"), Utc("2026-06-01T08:30:00")));
        Assert.False(daily.IsDue(Utc("2026-06-01T08:30:00"), Utc("2026-06-02T08:29:00")));

        var monday = CronSchedule.TryParse("0 9 * * 1")!;
        Assert.False(monday.IsDue(Utc("2026-12-22T00:00:00"), Utc("2026-12-27T23:00:00")));
        Assert.True(monday.IsDue(Utc("2026-12-22T00:00:00"), Utc("2026-12-28T09:00:00")));

        Assert.NotNull(CronSchedule.TryParse("*/15 8-17 1,15 * 1-5"));
        foreach (var bad in new[] { "", "* * * *", "60 * * * *", "* 24 * * *", "*/0 * * * *", "5-1 * * * *", "a * * * *" })
            Assert.Null(CronSchedule.TryParse(bad));
    }

    [Theory]
    [InlineData("""{"fliter":{}}""", """[{"type":"spawn_tasks"}]""")]
    [InlineData("""{"filter":{"op":"and","items":[]}}""", """[{"type":"spawn_tasks"}]""")]
    [InlineData("""{"filter":{"field":"licenseCount","operator":"gt","value":1}}""", """[{"type":"spawn_tasks"}]""")]
    [InlineData("""{"filter":{"field":"workType","operator":"gt","value":"x"}}""", """[{"type":"spawn_tasks"}]""")]
    [InlineData("""{"filter":{"field":"workType","operator":"eq","value":"x"}}""", """[{"type":"notify"}]""")]
    [InlineData("{}", """[{"type":"delete_everything"}]""")]
    [InlineData("{}", """[{"type":"notify","deepLinkUrl":"https://evil.example"}]""")]
    [InlineData("{}", """[{"type":"notify","roles":["Root"]}]""")]
    public void Validation_refuses_what_the_engine_cannot_run(string conditions, string actions)
        => Assert.NotNull(RuleValidation.Validate("Rule", conditions, actions, null));

    [Fact]
    public async Task Test_run_changes_nothing_and_the_run_acts_on_the_same_records()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        SamConsultancyProject Project(string name, string workType) => new()
        {
            Id = Guid.NewGuid(), AccountId = account.Id, ProjectName = name, WorkTypeCode = workType
        };
        var rule = new PlatformAutomationRule
        {
            Id = Guid.NewGuid(), Name = "Upgrades only", JobKey = "custom.rule",
            ActionsJson = """[{"type":"spawn_tasks"}]""",
            ConditionsJson = """{"filter":{"op":"or","items":[{"field":"workType","operator":"eq","value":"upgrade"},{"field":"customer","operator":"eq","value":"nobody"}]}}"""
        };
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            db.Accounts.Add(account);
            db.ConsultancyProjects.AddRange(Project("Wanted", "Upgrade"), Project("Other", "Migration"));
            var fromSow = Project("From its SOW", "Upgrade");
            fromSow.SowRequired = true;
            db.ConsultancyProjects.Add(fromSow);
            db.AutomationRules.Add(rule);
            await db.SaveChangesAsync();
        }

        // The endpoints answer "not configured" without a connection string, so the preview is called directly
        using var check = factory.Services.CreateScope();
        var context = check.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var step = Assert.Single(await RulePreview.RunAsync(context, rule, CancellationToken.None));
        Assert.Equal("Would create 5 task(s) on 1 project(s).", step.Summary);
        Assert.Equal("Contoso: Wanted (Upgrade)", Assert.Single(step.Items));
        Assert.False(context.ChangeTracker.HasChanges());
        Assert.Equal(0, await context.ConsultancyTasks.CountAsync());
        Assert.Equal(0, await context.AutomationJobRuns.CountAsync());
        Assert.Equal(0, await context.OutboxEvents.CountAsync());

        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(check.ServiceProvider);
        var run = await worker.RunRuleAsync(rule.Id, "Manual", CancellationToken.None);
        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(rule.Id, run.RuleId);
        Assert.Equal(5, await context.ConsultancyTasks.CountAsync());
    }

    [Fact]
    public async Task A_broken_filter_fails_the_run_instead_of_acting_on_everything()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var rule = new PlatformAutomationRule
        {
            Id = Guid.NewGuid(), Name = "Broken", ActionsJson = """[{"type":"mark_expired_renewals"}]""",
            ConditionsJson = """{"filter":{"field":"nope","operator":"eq","value":"x"}}"""
        };
        db.AutomationRules.Add(rule);
        db.AccountRenewals.Add(new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), EndDate = new DateOnly(2020, 1, 1) });
        await db.SaveChangesAsync();

        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var run = await worker.RunRuleAsync(rule.Id, "Manual", CancellationToken.None);
        Assert.Equal("Failed", run.Status);
        Assert.False((await db.AccountRenewals.AsNoTracking().SingleAsync()).IsExpired);
    }
}
