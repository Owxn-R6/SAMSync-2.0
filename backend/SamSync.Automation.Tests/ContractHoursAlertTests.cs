using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #552: the built-in "Contract Hours Running Low" rule. Off to start with; once per period, to the owner else the Leads.</summary>
public sealed class ContractHoursAlertTests
{
    [Theory]
    [InlineData(null, 20)]
    [InlineData("{\"thresholdPercent\":35}", 35)]
    [InlineData("{\"thresholdPercent\":0}", 20)]
    [InlineData("{\"thresholdPercent\":100}", 20)]
    [InlineData("not json", 20)]
    public void Threshold_defaults_to_twenty_percent(string? json, int percent) => Assert.Equal(percent, ContractHoursAlerts.Parse(json).ThresholdPercent);

    [Fact]
    public async Task Alerts_the_owner_once_per_period_when_less_than_the_threshold_is_left()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == ContractHoursAlerts.JobKey);
        Assert.False(rule.IsEnabled);
        Assert.Equal("{\"thresholdPercent\":20}", rule.ConditionsJson);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "olive@example.test", AppRole = "Support", IsActive = true };
        var low = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var fine = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        var noOwner = new SharedAccount { Id = Guid.NewGuid(), Name = "Northwind" };
        var start = today.AddDays(-5);
        SamTimeEntry Spent(Guid accountId, decimal hours, DateOnly? on = null)
            => new() { Id = Guid.NewGuid(), AccountId = accountId, UserId = owner.Id, EntryDate = on ?? today, Hours = hours };
        db.AddRange(owner, low, fine, noOwner,
            new SamAccountProfile { AccountId = low.Id, SamSupportUserId = owner.Id },
            new SamContractHours { AccountId = low.Id, HoursPerPeriod = 10, PeriodMonths = 1, PeriodStart = start },
            new SamContractHours { AccountId = fine.Id, HoursPerPeriod = 10, PeriodMonths = 1, PeriodStart = start },
            new SamContractHours { AccountId = noOwner.Id, HoursPerPeriod = 10, PeriodMonths = 1, PeriodStart = start },
            Spent(low.Id, 8.5m),                         // 15% left
            Spent(low.Id, 9, start.AddDays(-1)),         // last period's: doesn't count
            Spent(fine.Id, 8),                           // exactly 20% left: not below
            Spent(noOwner.Id, 11));                      // overrun
        await db.SaveChangesAsync();

        await worker.RunJobAsync(ContractHoursAlerts.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.contract.hours_low").Select(e => e.PayloadJson).ToListAsync();
        Assert.Equal(2, sent.Count);
        Assert.Contains(sent, p => p.Contains($"\"recipientUserId\":\"{owner.Id}\"") && p.Contains("running low: Contoso") && p.Contains("1.5 of 10 contracted hours left (15%)"));
        Assert.Contains(sent, p => p.Contains("used up: Northwind") && p.Contains("\"recipientUserId\":null") && p.Contains("\"recipientRoles\":[\"Lead\"]"));

        // Once per period
        await worker.RunJobAsync(ContractHoursAlerts.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(2, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.contract.hours_low"));
        Assert.Equal(start, (await db.ContractHours.AsNoTracking().SingleAsync(c => c.AccountId == low.Id)).AlertedPeriod);
    }
}
