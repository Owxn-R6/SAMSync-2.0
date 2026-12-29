using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #682: licence and device anomaly alerts.</summary>
public sealed class UsageAnomalyTests
{
    private static readonly DateOnly Day = new(2026, 12, 29);

    // Oldest first, one reading a day, the last one today
    private static List<UsageAnomalies.Reading> Series(string metric, params int[] values)
        => values.Select((v, i) => new UsageAnomalies.Reading(Guid.Empty, "SnowAtlas", metric, Day.AddDays(i - values.Length + 1), v)).ToList();

    [Theory]
    [InlineData(UsageAnomalies.DevicesReporting, 101, false)]  // within the range
    [InlineData(UsageAnomalies.DevicesReporting, 106, false)]  // outside it, but only 6%
    [InlineData(UsageAnomalies.DevicesReporting, 140, true)]   // spike
    [InlineData(UsageAnomalies.DevicesReporting, 60, true)]    // drop
    [InlineData(UsageAnomalies.Shortfall, 60, false)]          // a falling shortfall is good news
    [InlineData(UsageAnomalies.Shortfall, 140, true)]
    public void Only_an_unusual_change_from_the_recent_range_is_found(string metric, int newest, bool unusual)
        => Assert.Equal(unusual, UsageAnomalies.Detect(Series(metric, 98, 100, 102, 100, 99, 101, 100, newest), new()) is not null);

    [Fact]
    public void Too_little_history_says_nothing()
        => Assert.Null(UsageAnomalies.Detect(Series(UsageAnomalies.DevicesTotal, 100, 100, 100, 100, 100, 100, 10), new()));

    [Fact]
    public void Says_what_changed_and_by_how_much()
        => Assert.Equal("Reporting devices (Snow Atlas) fell to 60 from a usual 100 (down 40, 40%).", UsageAnomalies.Says(UsageAnomalies.DevicesReporting, "SnowAtlas", 60, 100));

    [Fact]
    public async Task Notifies_the_owner_once_and_ignores_stale_partial_and_failing_reads()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        Assert.False((await db.AutomationRules.SingleAsync(r => r.JobKey == UsageAnomalies.JobKey)).IsEnabled);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = LondonClock.Today();

        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "olive@example.test", AppRole = "Support", IsActive = true };
        SharedAccount Account(string name) => new() { Id = Guid.NewGuid(), Name = name };
        var (fell, stale, partial, broken) = (Account("Contoso"), Account("Fabrikam"), Account("Northwind"), Account("Tailspin"));
        var badConnection = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "SnowAtlas", ConsecutiveFailures = 1 };
        db.AddRange(owner, fell, stale, partial, broken, badConnection, new SamAccountProfile { AccountId = fell.Id, SamSupportUserId = owner.Id });
        await db.SaveChangesAsync();

        await using var orbit = OrbitDbContext.On(db);
        void Readings(Guid account, int newestAgo, Guid? connection = null, string breakdown = "{}")
        {
            for (var ago = newestAgo + 10; ago >= newestAgo; ago--)
                orbit.AccountMetricsDaily.Add(new OrbitAccountMetricDaily
                {
                    Id = Guid.NewGuid(), AccountId = account, ConnectionId = connection, SourcePlatform = "SnowAtlas", MetricDate = today.AddDays(-ago),
                    TotalDeviceCount = 200, ActiveDeviceCount = ago == newestAgo ? 80 : 190, BreakdownJson = ago == newestAgo ? breakdown : "{}"
                });
        }
        Readings(fell.Id, 0);
        Readings(stale.Id, 5);
        Readings(partial.Id, 0, breakdown: """{"errors":["inventoryPartial"]}""");
        Readings(broken.Id, 0, connection: badConnection.Id);
        await orbit.SaveChangesAsync();

        await worker.RunJobAsync(UsageAnomalies.JobKey, "Manual", CancellationToken.None);
        await worker.RunJobAsync(UsageAnomalies.JobKey, "Manual", CancellationToken.None);

        var sent = Assert.Single(await db.OutboxEvents.Where(e => e.EventType == UsageAnomalies.EventType).Select(e => e.PayloadJson).ToListAsync());
        Assert.Contains($"\"recipientUserId\":\"{owner.Id}\"", sent);
        Assert.Contains("fell to 80 from a usual 190", sent);
        var open = Assert.Single(await db.UsageAnomalies.AsNoTracking().ToListAsync());
        Assert.Equal((fell.Id, UsageAnomalies.DevicesReporting, 80, 190), (open.AccountId, open.Metric, open.Value, open.Usual));
        Assert.Null(open.EndedAt);

        // Back to normal closes it; a later fall would be a new change
        var latest = await orbit.AccountMetricsDaily.SingleAsync(m => m.AccountId == fell.Id && m.MetricDate == today);
        latest.ActiveDeviceCount = 190;
        await orbit.SaveChangesAsync();
        await worker.RunJobAsync(UsageAnomalies.JobKey, "Manual", CancellationToken.None);
        Assert.NotNull((await db.UsageAnomalies.AsNoTracking().SingleAsync()).EndedAt);
    }
}
