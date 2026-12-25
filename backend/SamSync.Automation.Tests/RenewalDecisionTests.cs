using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #549: the built-in "Renewal Decision Due" rule. Off to start with; once per decide-by day, to the owner else the Leads.</summary>
public sealed class RenewalDecisionTests
{
    [Theory]
    [InlineData(null, 6)]
    [InlineData("{\"months\":9}", 9)]
    [InlineData("{\"months\":0}", 6)]
    [InlineData("{\"months\":25}", 6)]
    [InlineData("not json", 6)]
    public void Months_default_to_six(string? json, int months) => Assert.Equal(months, RenewalDecisions.Parse(json).Months);

    [Fact]
    public async Task Reminds_once_per_decide_by_day_when_the_decision_is_within_the_rules_months()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == RenewalDecisions.JobKey);
        Assert.False(rule.IsEnabled);
        Assert.Equal("{\"months\":6}", rule.ConditionsJson);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "olive@example.test", AppRole = "Lead", IsActive = true };
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        // Three months' notice: an end date eight months away must be decided in five
        var service = new SamService { Id = Guid.NewGuid(), Name = "Made-up service", NoticeAmount = 3, NoticeUnit = "months" };
        SharedAccountRenewal Renewal(DateOnly end, Guid? serviceId = null, Guid? ownerId = null, string outcome = "Open", string? answer = null)
            => new() { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = end.AddYears(-1), EndDate = end, ServiceId = serviceId, OwnerUserId = ownerId, Outcome = outcome, Answer = answer };
        var withNotice = Renewal(today.AddMonths(8), service.Id, owner.Id);
        var noNotice = Renewal(today.AddMonths(5));
        db.AddRange(owner, account, service, withNotice, noNotice,
            Renewal(today.AddMonths(7)),                                   // no notice recorded, seven months: not yet
            Renewal(today.AddMonths(2), answer: "Staying"),
            Renewal(today.AddMonths(2), outcome: "Renewed"));
        await db.SaveChangesAsync();

        await worker.RunJobAsync(RenewalDecisions.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.renewal.decision_due").Select(e => e.PayloadJson).ToListAsync();
        Assert.Equal(2, sent.Count);
        Assert.Contains(sent, p => p.Contains($"\"recipientUserId\":\"{owner.Id}\"") && p.Contains($"by {today.AddMonths(5):d MMM yyyy}"));
        Assert.Contains(sent, p => p.Contains($"\"renewalId\":\"{noNotice.Id}\"") && p.Contains("\"recipientUserId\":null") && p.Contains("\"recipientRoles\":[\"Lead\"]"));

        // Once per decide-by day, until it moves
        await worker.RunJobAsync(RenewalDecisions.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(2, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.renewal.decision_due"));
        (await db.AccountRenewals.SingleAsync(r => r.Id == noNotice.Id)).EndDate = today.AddMonths(4);
        await db.SaveChangesAsync();
        await worker.RunJobAsync(RenewalDecisions.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(3, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.renewal.decision_due"));
    }
}
