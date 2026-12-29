using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #665: one email per person at 07:00 London with what is unread and what is due today.</summary>
public sealed class DailyDigestTests
{
    [Theory]
    [InlineData("2026-07-01T05:59:00Z", "2026-07-01T06:00:00Z")] // British Summer Time
    [InlineData("2026-12-01T06:59:00Z", "2026-12-01T07:00:00Z")]
    public async Task Seeded_for_0700_London(string before, string at)
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == NotificationTypes.DailyDigestJob);
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, rule.ScheduleCron));
        var cron = CronSchedule.TryParse(rule.ScheduleCron)!;
        var since = DateTimeOffset.Parse(before).AddHours(-1);
        Assert.False(cron.IsDue(since, DateTimeOffset.Parse(before)));
        Assert.True(cron.IsDue(since, DateTimeOffset.Parse(at)));
    }

    [Fact]
    public async Task Lists_recent_unread_non_urgent_notifications_and_work_due_today()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var now = new DateTimeOffset(2026, 7, 2, 6, 0, 0, TimeSpan.Zero); // 07:00 London
        var today = new DateOnly(2026, 7, 2);
        var user = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@example.test", AppRole = "Support" };
        var optedOut = new SharedUser { Id = Guid.NewGuid(), FullName = "Alex Kim", Email = "alex@example.test", AppRole = "Support" };
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        db.Users.AddRange(user, optedOut);
        db.Accounts.Add(account);
        db.UserPreferences.AddRange(
            new SharedUserPreference { UserId = user.Id, MutedNotificationTypes = """["samsync.account.created"]""" },
            new SharedUserPreference { UserId = optedOut.Id, IsMorningSummaryEnabled = false });
        PlatformNotification Note(string title, string type = "samsync.renewal.expired", bool read = false, int hoursAgo = 2, Guid? to = null) => new()
        {
            Id = Guid.NewGuid(), RecipientUserId = to ?? user.Id, SourceApp = "samsync", EventType = type, DedupeKey = title,
            Title = title, Message = "m", IsRead = read, CreatedAt = now.AddHours(-hoursAgo), DeepLinkUrl = "/accounts"
        };
        db.Notifications.AddRange(
            Note("wanted"),
            Note("read already", read: true),
            Note("too old", hoursAgo: 25),
            Note("urgent", "samsync.escalation.lead"),
            Note("muted", "samsync.account.created"),
            Note("weekly", "samsync.digest.weekly"),
            Note("opted out", to: optedOut.Id));
        db.ConsultancyTasks.AddRange(
            new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Upgrade", AssignedUserId = user.Id, BookedAt = new DateTimeOffset(2026, 7, 2, 0, 0, 0, TimeSpan.Zero) },
            new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Later", AssignedUserId = user.Id, BookedAt = now.AddDays(1) });
        db.AccountActivities.Add(new SamAccountActivity
        {
            Id = Guid.NewGuid(), AccountId = account.Id, ActivityDate = today.AddDays(-9), ActivityType = "Call",
            FollowUpDate = today, FollowUpOwnerUserId = user.Id
        });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = account.Id, SamSupportUserId = user.Id });
        db.AccountRenewals.AddRange(
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, EndDate = today.AddDays(30), NextAction = "Send quote", NextActionDue = today },
            new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, EndDate = today.AddDays(30), NextAction = "Done with", NextActionDue = today, Outcome = "Lost" });
        db.CalendarEvents.AddRange(
            new SamCalendarEvent { Id = Guid.NewGuid(), AccountId = account.Id, Title = "Review", ScheduledDate = today, StartsAt = now.AddHours(3) },
            new SamCalendarEvent { Id = Guid.NewGuid(), AccountId = account.Id, Title = "Called off", ScheduledDate = today, Status = "Cancelled" });
        await db.SaveChangesAsync();

        var digest = Assert.Single(await DailyDigest.BuildAsync(db, now, CancellationToken.None));
        Assert.Equal(user.Id, digest.UserId);
        var lines = digest.Sections.ToDictionary(s => s.Title, s => s.Lines.Select(l => l.Text).ToList());
        Assert.Equal(["wanted: m"], lines["Unread notifications"]);
        Assert.Equal(["Task: Upgrade", "Contoso: Call follow-up", "Contoso: renewal follow-up: Send quote", "Contoso: Review at 10:00"],
            lines["Due today"]);
    }
}
