using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #176: one weekly digest per owner, on time, only when there is something to say.</summary>
public sealed class WeeklyDigestTests
{
    private static DateTimeOffset Utc(string s) => DateTimeOffset.Parse(s + "Z", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Due_once_a_week_at_UK_time_in_summer_and_winter()
    {
        var s = DigestSettings.Parse("{\"dayOfWeek\":\"Monday\",\"time\":\"07:30\"}");
        var lastWeek = Utc("2026-06-22T06:30:00");
        // 29 June is a Monday: 07:30 BST is 06:30 UTC
        Assert.False(WeeklyDigest.IsDue(s, lastWeek, Utc("2026-06-29T06:29:00")));
        Assert.True(WeeklyDigest.IsDue(s, lastWeek, Utc("2026-06-29T06:30:00")));
        Assert.False(WeeklyDigest.IsDue(s, Utc("2026-06-29T06:30:00"), Utc("2026-07-05T23:00:00")));
        // 4 January 2027 is a Monday in GMT
        Assert.False(WeeklyDigest.IsDue(s, Utc("2026-12-28T07:30:00"), Utc("2027-01-04T07:29:00")));
        Assert.True(WeeklyDigest.IsDue(s, Utc("2026-12-28T07:30:00"), Utc("2027-01-04T07:30:00")));
        // A missed Monday is caught up later in the week
        Assert.True(WeeklyDigest.IsDue(s, lastWeek, Utc("2026-07-02T12:00:00")));
        Assert.Equal(new DigestSettings(), DigestSettings.Parse("{\"dayOfWeek\":\"9\",\"time\":\"late\",\"renewalDays\":0}"));
        Assert.Equal(new DigestSettings(DayOfWeek.Friday, 9 * 60, 90),
            DigestSettings.Parse("{\"dayOfWeek\":\"friday\",\"time\":\"09:00\",\"renewalDays\":90}"));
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
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = mine.Id, EndDate = today.AddDays(120) });
        db.Contacts.Add(new SharedContact
        {
            Id = Guid.NewGuid(), AccountId = mine.Id, FullName = "Chris Champion", StakeholderRole = "Champion",
            ApplicationLastActiveAt = now.AddDays(-200)
        });
        db.ConsultancyTasks.Add(new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Upgrade", AssignedUserId = owner.Id, BookedAt = now.AddDays(-3) });
        db.AccountActivities.Add(new SamAccountActivity
        {
            Id = Guid.NewGuid(), AccountId = mine.Id, ActivityDate = today.AddDays(-90), FollowUpDate = today.AddDays(-1), FollowUpOwner = "sam lee"
        });
        await db.SaveChangesAsync();

        var digest = Assert.Single(await WeeklyDigest.BuildAsync(db, new DigestSettings(), new EscalationThresholds(), now, CancellationToken.None));
        Assert.Equal(owner.Id, digest.UserId);
        var lines = digest.Sections.ToDictionary(s => s.Title, s => s.Lines);
        Assert.Single(lines["HOT customers"]);
        Assert.Single(lines["Renewals due in 60 days, notice not served"]);
        Assert.Equal(2, lines["Warning signs"].Count);
        Assert.Equal(2, lines["Tasks and follow-ups"].Count);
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
