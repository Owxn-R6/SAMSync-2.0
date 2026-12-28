using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #27: with two replicas, a scheduled job runs once.</summary>
public sealed class JobLockTests
{
    [Fact]
    public async Task ScheduledRules_AreSkippedWhileAnotherReplicaHoldsTheLock_ThenRunOnce()
    {
        var dbName = $"joblock-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.ForwardPlatformDbContext();
        services.AddScoped<IMessageBus, PostgresOutboxMessageBus>();
        services.AddLogging();
        using var provider = services.BuildServiceProvider();

        var jobLock = new LocalJobLock();
        ScheduledAutomationWorker Replica() => new(provider.GetRequiredService<IServiceScopeFactory>(), null!,
            new ConfigurationBuilder().Build(), NullLogger<ScheduledAutomationWorker>.Instance, jobLock);
        async Task<int> Runs()
        {
            using var scope = provider.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<SamSyncDbContext>().AutomationJobRuns.CountAsync();
        }

        await using (await jobLock.AcquireAsync("automation:rules", wait: false, default))
        {
            await Replica().RunDueScheduledRulesAsync(default);
            Assert.Equal(0, await Runs());
        }

        await Task.WhenAll(Replica().RunDueScheduledRulesAsync(default), Replica().RunDueScheduledRulesAsync(default));

        using var check = provider.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        // All but the ones on a cron (the weekly digest, the account plan reminders), which wait for their day and time
        Assert.Equal(await db.AutomationRules.CountAsync(r => r.ScheduleCron == null), await Runs());
    }

    [Fact]
    public async Task PostgresLock_IsExclusiveUntilReleased()
    {
        var cs = TestEnvironment.Postgres;

        var job = $"test:{Guid.NewGuid():N}";
        var first = new PostgresJobLock(cs);
        var second = new PostgresJobLock(cs);
        await using (await first.AcquireAsync(job, wait: true, default))
        {
            Assert.Null(await second.AcquireAsync(job, wait: false, default));
        }
        await using var again = await second.AcquireAsync(job, wait: true, default);
        Assert.NotNull(again);
    }
}
