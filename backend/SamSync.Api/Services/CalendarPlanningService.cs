using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Services;

/// <summary>
/// Plans the calendar every hour, so a new customer, a renewal or a service recorded in ORBIT has its reviews without anybody clicking Sync.
/// Only the live database: the demo one is still planned with the button.
/// </summary>
public sealed class CalendarPlanningService(IServiceScopeFactory scopes, IJobLock jobLock, ILogger<CalendarPlanningService> logger) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromMinutes(1), Every = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(First, stoppingToken);
            using var timer = new PeriodicTimer(Every);
            do await PlanAsync(stoppingToken); while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    public async Task PlanAsync(CancellationToken ct)
    {
        try
        {
            await using var held = await jobLock.AcquireAsync("samsync-calendar-planning", wait: false, ct);
            if (held is null) return; // another copy of the app is doing it
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetLivePlatformDb() is not { } db) return;
            var planner = new PostgresCalendarRulePlanner(db, db);
            foreach (var id in await db.CalendarScheduleRules.AsNoTracking().Where(r => r.IsActive).Select(r => r.Id).ToListAsync(ct))
            {
                await planner.SyncRuleEventsAsync(id, string.Empty, ct, automatic: true);
                db.ChangeTracker.Clear();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The calendar could not be planned. It's tried again in an hour.");
        }
    }
}
