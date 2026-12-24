using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #176: one weekly digest per owner, on time, only when there is something to say.</summary>
public sealed class WeeklyDigestTests
{
    [Fact]
    public async Task Seeded_as_Monday_0730_with_a_90_day_window_and_the_rule_builder_can_save_it()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == WeeklyDigest.JobKey);
        Assert.Equal("30 7 * * 1", rule.ScheduleCron);
        Assert.Equal(new DigestSettings(90), DigestSettings.Parse(rule.ConditionsJson));
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, rule.ScheduleCron));
        Assert.NotNull(RuleValidation.Validate(rule.Name, "{\"renewalDays\":0}", rule.ActionsJson, rule.ScheduleCron));
        Assert.Equal(new DigestSettings(), DigestSettings.Parse("{\"renewalDays\":0}"));
        var step = Assert.Single(await RulePreview.RunAsync(db, rule, CancellationToken.None));
        Assert.Equal("digest", step.Action);
    }

    [Fact]
    public async Task Each_owner_gets_their_own_items_and_opting_out_or_having_nothing_sends_nothing()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        SharedUser User(string name) => new() { Id = Guid.NewGuid(), FullName = name, Email = $"{name[..3]}@example.test", AppRole = "Support" };
        var owner = User("Sam Lee");
        var optedOut = User("Alex Kim");
        var idle = User("Jo Park");
        var mine = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso <Ltd>" };
        var theirs = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        db.Users.AddRange(owner, optedOut, idle);
        db.Accounts.AddRange(mine, theirs);
        db.AccountProfiles.AddRange(
            new SamAccountProfile { AccountId = mine.Id, IsHotCustomer = true, SamSupportUserId = owner.Id },
            new SamAccountProfile { AccountId = theirs.Id, IsHotCustomer = true, SamSupportUserId = optedOut.Id });
        db.UserPreferences.Add(new SharedUserPreference { UserId = optedOut.Id, IsMorningSummaryEnabled = false });
        db.AccountRenewals.AddRange(
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = mine.Id, EndDate = today.AddDays(30) },
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = mine.Id, EndDate = today.AddDays(40), IsNoticeServed = true },
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = mine.Id, EndDate = today.AddDays(91) });
        db.Contacts.Add(new SharedContact
        {
            Id = Guid.NewGuid(), AccountId = mine.Id, FullName = "Chris Champion", StakeholderRole = "Champion",
            ApplicationLastActiveAt = now.AddDays(-200)
        });
        db.ConsultancyTasks.Add(new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Upgrade", AssignedUserId = owner.Id, BookedAt = now.AddDays(-3) });
        db.AccountActivities.AddRange(new SamAccountActivity
        {
            Id = Guid.NewGuid(), AccountId = mine.Id, ActivityDate = today.AddDays(-90), FollowUpDate = today.AddDays(-1), FollowUpOwner = "sam lee"
        }, new SamAccountActivity
        {
            // Picked as a user: the id wins over a name that no longer matches
            Id = Guid.NewGuid(), AccountId = mine.Id, ActivityDate = today.AddDays(-91), FollowUpDate = today, FollowUpOwner = "Samuel L.", FollowUpOwnerUserId = owner.Id
        });
        await db.SaveChangesAsync();

        var digest = Assert.Single(await WeeklyDigest.BuildAsync(db, new DigestSettings(), new EscalationThresholds(), now, CancellationToken.None));
        Assert.Equal(owner.Id, digest.UserId);
        var lines = digest.Sections.ToDictionary(s => s.Title, s => s.Lines);
        Assert.Single(lines["HOT customers"]);
        Assert.Single(lines["Renewals due in 90 days, notice not served"]);
        Assert.Equal(2, lines["Warning signs"].Count);
        Assert.Equal(3, lines["Tasks and follow-ups"].Count);
        Assert.DoesNotContain(digest.Sections.SelectMany(s => s.Lines), l => l.Text.Contains("Fabrikam"));

        var (text, html) = WeeklyDigest.Render(digest, "https://sam.example.test/");
        Assert.Contains($"https://sam.example.test/accounts/{mine.Id}", text);
        Assert.Contains("Contoso &lt;Ltd&gt;", html);
        Assert.DoesNotContain("<Ltd>", html);

        await worker.RunJobAsync(WeeklyDigest.JobKey, "Manual", CancellationToken.None);
        var sent = Assert.Single(await db.OutboxEvents.Where(e => e.EventType == "samsync.digest.weekly").ToListAsync());
        Assert.Contains(owner.Id.ToString(), sent.PayloadJson);

        // Freshly seeded: it waits for its first slot rather than sending on start-up
        await worker.RunDueScheduledRulesAsync(CancellationToken.None);
        Assert.Equal(1, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.digest.weekly"));
    }
}
