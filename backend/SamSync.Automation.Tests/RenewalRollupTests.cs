using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #435: the daily renewal check moves the account's next renewal date but leaves its device count alone.</summary>
public sealed class RenewalRollupTests
{
    [Fact]
    public async Task Rollup_sets_the_next_renewal_date_and_keeps_the_device_count()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(90));
        db.Accounts.Add(account);
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = account.Id, DeviceCount = 950, DeviceCountSetAt = DateTimeOffset.UtcNow });
        db.AccountRenewals.Add(new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = end.AddYears(-1), EndDate = end, LicenseCount = 1500 });
        await db.SaveChangesAsync();

        await worker.RunJobAsync("renewals.expiry_check", "Manual", CancellationToken.None);

        var profile = await db.AccountProfiles.AsNoTracking().SingleAsync();
        Assert.Equal((end, 950), (profile.NextRenewalDate!.Value, profile.DeviceCount!.Value));
    }
}
