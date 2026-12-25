using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #179: QBR and plan review reminders, once per due date, to the people the owner decided.</summary>
public sealed class AccountPlanReminderTests
{
    [Fact]
    public async Task QBRs_and_reviews_remind_14_days_ahead_once_to_the_owner_else_SAM_Support_else_Leads()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        Assert.Equal("0 7 * * *", (await db.AutomationRules.SingleAsync(r => r.JobKey == AccountPlans.JobKey)).ScheduleCron);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        SharedUser User(string name, bool active = true) => new() { Id = Guid.NewGuid(), FullName = name, Email = $"{name[..3].ToLowerInvariant()}@example.test", AppRole = "Support", IsActive = active };
        var (owner, support, gone) = (User("Olive Owner"), User("Sam Support"), User("Gil Gone", active: false));
        SharedAccount Account(string name, bool retired = false) => new() { Id = Guid.NewGuid(), Name = name, RetiredAt = retired ? DateTimeOffset.UtcNow : null };
        var (contoso, fabrikam, northwind, later, retired) = (Account("Contoso"), Account("Fabrikam"), Account("Northwind"), Account("Later Ltd"), Account("Gone Ltd", retired: true));
        db.Users.AddRange(owner, support, gone);
        db.Accounts.AddRange(contoso, fabrikam, northwind, later, retired);
        db.AccountProfiles.AddRange(
            new SamAccountProfile { AccountId = fabrikam.Id, SamSupportUserId = support.Id },
            new SamAccountProfile { AccountId = northwind.Id, SamSupportUserId = gone.Id });
        db.AccountPlans.AddRange(
            // Last QBR four months ago, quarterly: overdue, to its owner
            new SamAccountPlan { AccountId = contoso.Id, QbrCadenceMonths = 3, QbrCadenceSetOn = today.AddYears(-1), QbrOwnerUserId = owner.Id },
            // No owner: SAM Support
            new SamAccountPlan { AccountId = fabrikam.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-1).AddDays(10) },
            // Due in 10 days, owner has left and so has SAM Support: all Leads
            new SamAccountPlan { AccountId = northwind.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-1).AddDays(10), QbrOwnerUserId = gone.Id },
            // Due in 20 days: not yet
            new SamAccountPlan { AccountId = later.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-1).AddDays(20), QbrOwnerUserId = owner.Id },
            new SamAccountPlan { AccountId = retired.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-2), QbrOwnerUserId = owner.Id });
        db.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = contoso.Id, ActivityType = "QBR", ActivityDate = today.AddMonths(-4), Summary = "Q3 review" });
        var risk = new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Kind = "Risk", Title = "Renewal at risk", OwnerUserId = owner.Id, ReviewDate = today.AddDays(-1) };
        db.AccountPlanItems.AddRange(risk,
            new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Kind = "Goal", Title = "Due today", OwnerUserId = owner.Id, ReviewDate = today },
            new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Kind = "Goal", Title = "Nobody owns it", ReviewDate = today.AddDays(-3) },
            new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = northwind.Id, Kind = "Objective", Title = "Owner has left", OwnerUserId = gone.Id, ReviewDate = today.AddDays(14) },
            new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Kind = "Goal", Title = "Not yet", OwnerUserId = owner.Id, ReviewDate = today.AddDays(15) });
        await db.SaveChangesAsync();

        await worker.RunJobAsync(AccountPlans.JobKey, "Manual", CancellationToken.None);
        async Task<List<string>> Sent(string type) => await db.OutboxEvents.Where(e => e.EventType == type).Select(e => e.PayloadJson).ToListAsync();
        var qbrs = await Sent("samsync.account_plan.qbr_due");
        Assert.Equal(3, qbrs.Count);
        Assert.All(qbrs, p => Assert.Contains("\"channels\":[\"in_app\"]", p));
        Assert.Contains(qbrs, p => p.Contains("QBR overdue: Contoso") && p.Contains($"\"recipientUserId\":\"{owner.Id}\""));
        Assert.Contains(qbrs, p => p.Contains("Fabrikam") && p.Contains($"\"recipientUserId\":\"{support.Id}\""));
        Assert.Contains(qbrs, p => p.Contains("QBR due: Northwind") && p.Contains("\"recipientUserId\":null") && p.Contains("\"recipientRoles\":[\"Lead\"]"));
        var reviews = await Sent("samsync.account_plan.review_due");
        Assert.Equal(4, reviews.Count);
        Assert.All(reviews, p => Assert.Contains("\"channels\":[\"in_app\"]", p));
        Assert.Contains(reviews, p => p.Contains("Risk review overdue: Fabrikam") && p.Contains($"\"recipientUserId\":\"{owner.Id}\""));
        Assert.Contains(reviews, p => p.Contains("Goal review due: Fabrikam") && p.Contains("Due today") && p.Contains($"\"recipientUserId\":\"{owner.Id}\""));
        Assert.Contains(reviews, p => p.Contains("Nobody owns it") && p.Contains($"\"recipientUserId\":\"{support.Id}\""));
        Assert.Contains(reviews, p => p.Contains("Owner has left") && p.Contains("\"recipientUserId\":null") && p.Contains("\"recipientRoles\":[\"Lead\"]"));
        Assert.DoesNotContain(reviews, p => p.Contains("Not yet"));

        // Already reminded about these due dates: nothing more, until a new review date passes
        await worker.RunJobAsync(AccountPlans.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(7, await db.OutboxEvents.CountAsync(e => e.EventType.StartsWith("samsync.account_plan.")));
        (await db.AccountPlanItems.SingleAsync(i => i.Id == risk.Id)).ReviewDate = today.AddDays(-2);
        await db.SaveChangesAsync();
        await worker.RunJobAsync(AccountPlans.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(8, await db.OutboxEvents.CountAsync(e => e.EventType.StartsWith("samsync.account_plan.")));
    }
}
