using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #665: one email per person at 07:00 London with what was held for it and what is due today.</summary>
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
        Assert.False(rule.IsEnabled);
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, rule.ScheduleCron));
        var cron = CronSchedule.TryParse(rule.ScheduleCron)!;
        var since = DateTimeOffset.Parse(before).AddHours(-1);
        Assert.False(cron.IsDue(since, DateTimeOffset.Parse(before)));
        Assert.True(cron.IsDue(since, DateTimeOffset.Parse(at)));
    }

    [Fact]
    public async Task Sending_queues_one_email_and_marks_what_it_held_so_it_goes_once()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var user = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@example.test", AppRole = "Support" };
        db.Users.Add(user);
        db.Notifications.Add(new PlatformNotification
        {
            Id = Guid.NewGuid(), RecipientUserId = user.Id, EventType = "samsync.renewal.expired", Title = "held", Message = "m", DigestPending = true
        });
        await db.SaveChangesAsync();
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        // The job goes by today's date, and sends nothing at a weekend
        var weekend = LondonClock.Today().DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

        await worker.RunJobAsync(NotificationTypes.DailyDigestJob, "Manual", CancellationToken.None);
        await worker.RunJobAsync(NotificationTypes.DailyDigestJob, "Manual", CancellationToken.None);

        Assert.Equal(weekend ? 0 : 1, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.digest.daily"));
        Assert.Equal(weekend, (await db.Notifications.AsNoTracking().SingleAsync()).DigestPending);
    }

    [Fact]
    public async Task Lists_held_notifications_however_old_and_work_due_today()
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
        PlatformNotification Note(string title, string type = "samsync.renewal.expired", bool read = false, int hoursAgo = 2, Guid? to = null, bool held = true) => new()
        {
            Id = Guid.NewGuid(), RecipientUserId = to ?? user.Id, SourceApp = "samsync", EventType = type, DedupeKey = title,
            Title = title, Message = "m", IsRead = read, CreatedAt = now.AddHours(-hoursAgo), DeepLinkUrl = "/accounts", DigestPending = held
        };
        db.Notifications.AddRange(
            Note("wanted"),
            Note("read already", read: true, hoursAgo: 1),
            Note("days old", hoursAgo: 80),
            Note("not held", held: false),
            Note("muted", "samsync.account.created"),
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

        var dealtWith = new List<PlatformNotification>();
        var digest = Assert.Single(await DailyDigest.BuildAsync(db, now, CancellationToken.None, dealtWith));
        // The muted one is dropped; the opted-out person's stays held
        Assert.Equal(["days old", "muted", "read already", "wanted"], dealtWith.Select(n => n.Title).Order());
        Assert.Equal(user.Id, digest.UserId);
        var lines = digest.Sections.ToDictionary(s => s.Title, s => s.Lines.Select(l => l.Text).ToList());
        Assert.Equal(["days old: m", "wanted: m", "read already: m"], lines["Notifications"]);
        // Saturday and Sunday (London): nothing goes, so it is all still there on Monday
        foreach (var day in new[] { 4, 5 })
            Assert.Empty(await DailyDigest.BuildAsync(db, new DateTimeOffset(2026, 7, day, 6, 0, 0, TimeSpan.Zero), CancellationToken.None));
        Assert.Contains(await DailyDigest.BuildAsync(db, new DateTimeOffset(2026, 7, 6, 6, 0, 0, TimeSpan.Zero), CancellationToken.None),
            d => d.Sections.Any(s => s.Title == "Notifications"));
        Assert.Equal(["Task: Upgrade", "Contoso: Call follow-up", "Contoso: renewal follow-up: Send quote", "Contoso: Review at 10:00"],
            lines["Due today"]);
    }
}
