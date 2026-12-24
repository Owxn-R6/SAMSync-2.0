using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #179: overdue QBRs and plan reviews remind their owner once per due date, by id, never a role.</summary>
public sealed class AccountPlanReminderTests
{
    [Fact]
    public async Task Each_overdue_QBR_and_review_reminds_its_owner_once_and_ownerless_or_retired_ones_remind_nobody()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        Assert.Equal("0 7 * * *", (await db.AutomationRules.SingleAsync(r => r.JobKey == AccountPlans.JobKey)).ScheduleCron);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "owner@example.test", AppRole = "Support" };
        var (contoso, fabrikam, retired) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" },
            new SharedAccount { Id = Guid.NewGuid(), Name = "Gone Ltd", RetiredAt = DateTimeOffset.UtcNow });
        db.Users.Add(owner);
        db.Accounts.AddRange(contoso, fabrikam, retired);
        db.AccountPlans.AddRange(
            // Last QBR four months ago on a quarterly cadence: overdue
            new SamAccountPlan { AccountId = contoso.Id, QbrCadenceMonths = 3, QbrCadenceSetOn = today.AddYears(-1), QbrOwnerUserId = owner.Id },
            // Overdue but nobody owns it
            new SamAccountPlan { AccountId = fabrikam.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-2) },
            new SamAccountPlan { AccountId = retired.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-2), QbrOwnerUserId = owner.Id });
        db.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = contoso.Id, ActivityType = "QBR", ActivityDate = today.AddMonths(-4), Summary = "Q3 review" });
        var risk = new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Kind = "Risk", Title = "Renewal at risk", OwnerUserId = owner.Id, ReviewDate = today.AddDays(-1) };
        db.AccountPlanItems.AddRange(risk,
            new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Kind = "Goal", Title = "Not due yet", OwnerUserId = owner.Id, ReviewDate = today });
        await db.SaveChangesAsync();

        await worker.RunJobAsync(AccountPlans.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.account_plan.overdue").Select(e => e.PayloadJson).ToListAsync();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, p => Assert.Contains($"\"recipientUserId\":\"{owner.Id}\"", p));
        Assert.All(sent, p => Assert.DoesNotContain("recipientRoles", p));
        Assert.Contains(sent, p => p.Contains("QBR overdue: Contoso"));
        Assert.Contains(sent, p => p.Contains("Risk review overdue: Fabrikam"));

        // Already reminded about these due dates: nothing more, until a new review date passes
        await worker.RunJobAsync(AccountPlans.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(2, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.account_plan.overdue"));
        (await db.AccountPlanItems.SingleAsync(i => i.Id == risk.Id)).ReviewDate = today.AddDays(-2);
        await db.SaveChangesAsync();
        await worker.RunJobAsync(AccountPlans.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(3, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.account_plan.overdue"));
    }
}
