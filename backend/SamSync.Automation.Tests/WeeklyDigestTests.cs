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

    // Issue #172: ORBIT's band change over the week and its Snow Atlas findings, read from ORBIT's saved readings on real Postgres
    [Fact]
    public async Task Repeats_ORBITs_band_change_and_Snow_Atlas_warnings_without_scoring()
    {
        await OrbitContextPostgresTests.WithDatabaseAsync(async connection =>
        {
            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@example.test", AppRole = "Support" };
            var slipping = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso", IsActive = true };
            var steady = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam", IsActive = true };
            await using (var db = OrbitContextPostgresTests.Open(connection))
            {
                db.Users.Add(owner);
                db.Accounts.AddRange(slipping, steady);
                // Recent contact logged, so the only warning signs are ORBIT's
                db.AccountProfiles.AddRange(
                    new SamAccountProfile { AccountId = slipping.Id, SamSupportUserId = owner.Id },
                    new SamAccountProfile { AccountId = steady.Id, SamSupportUserId = owner.Id });
                db.AccountActivities.AddRange(
                    new SamAccountActivity { Id = Guid.NewGuid(), AccountId = slipping.Id, ActivityDate = today },
                    new SamAccountActivity { Id = Guid.NewGuid(), AccountId = steady.Id, ActivityDate = today });
                await db.SaveChangesAsync();
                await using var orbit = OrbitDbContext.On(db);
                OrbitAccountMetricDaily Day(SharedAccount a, int daysAgo, string json) => new()
                {
                    Id = Guid.NewGuid(), AccountId = a.Id, MetricDate = today.AddDays(-daysAgo), SourcePlatform = "SnowAtlas", HealthJson = json
                };
                orbit.AccountMetricsDaily.AddRange(
                    Day(slipping, 8, """{"score":85,"band":"green"}"""),
                    // A score of 30 with ORBIT's band amber: the band is copied, never worked out from the number
                    Day(slipping, 0, """
                        {"score":30,"band":"amber",
                         "fixes":[{"key":"connector|M365","title":"Snow Atlas connector M365: last sync 9 days ago","level":"red"},
                                  {"key":"coverage","title":"Raise device reporting","level":"amber"}],
                         "extenders":[{"name":"HOST-A","state":"red"},{"name":"HOST-B","state":"amber"},
                                      {"name":"HOST-C","state":"green"},{"name":"HOST-D","state":"red","disabled":true}]}
                        """),
                    Day(steady, 9, """{"score":40,"band":"red"}"""),
                    Day(steady, 1, """{"score":45,"band":"red","extenders":"not a list"}"""));
                await orbit.SaveChangesAsync();
            }

            await using var read = OrbitContextPostgresTests.Open(connection);
            var digest = Assert.Single(await WeeklyDigest.BuildAsync(read, new DigestSettings(), new EscalationThresholds(), now, CancellationToken.None));
            var lines = digest.Sections.ToDictionary(s => s.Title, s => s.Lines.Select(l => l.Text).ToList());
            Assert.Equal(["Contoso: Green to Amber (score 30)"], lines["ORBIT health changed this week"]);
            Assert.Equal(
            [
                "Contoso: Snow Atlas connector M365: last sync 9 days ago",
                "Contoso: Snow Atlas host HOST-A is Red: not running",
                "Contoso: Snow Atlas host HOST-B is Amber: running with errors",
            ], lines["Warning signs"]);
            Assert.All(digest.Sections.SelectMany(s => s.Lines), l => Assert.Equal($"/accounts/{slipping.Id}", l.Link));
        });
    }
}
