using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Services;

/// <summary>
/// Plans the calendar every hour, so a new customer, a renewal or a service recorded in ORBIT has its reviews without anybody clicking Sync.
/// Only the live database: the demo one is still planned with the button. Issue #565: it also looks each minute for the admin console's
/// Run now, and records each run in platform.scheduled_job_state.
/// </summary>
public sealed class CalendarPlanningService(IServiceScopeFactory scopes, IJobLock jobLock, ILogger<CalendarPlanningService> logger) : BackgroundService
{
    private static readonly TimeSpan First = TimeSpan.FromMinutes(1), Every = TimeSpan.FromHours(1), Look = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(First, stoppingToken);
            var next = DateTimeOffset.MinValue;
            using var timer = new PeriodicTimer(Look);
            do
            {
                var due = DateTimeOffset.UtcNow >= next;
                if (due) next = DateTimeOffset.UtcNow + Every;
                if (await AskedAsync(stoppingToken) || due) await PlanAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <summary>Takes the admin console's Run now, if there is one.</summary>
    public async Task<bool> AskedAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        if (scope.ServiceProvider.GetLivePlatformDb() is not { } db) return false;
        try { return await ScheduledJobState.TakeRequestAsync(db, ScheduledJobState.CalendarPlanning, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Couldn't look for a Run now of the calendar planning: {Kind}", ex.GetType().Name);
            return false;
        }
    }

    public async Task PlanAsync(CancellationToken ct)
    {
        try
        {
            // Busy: another copy of the app is planning now, which is what a Run now asked for
            await using var held = await jobLock.AcquireAsync("samsync-calendar-planning", wait: false, ct);
            if (held is null) return;
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetLivePlatformDb() is not { } db) return;
            await RecordAsync(() => ScheduledJobState.StartedAsync(db, ScheduledJobState.CalendarPlanning, ct));
            var ok = false;
            try
            {
                var planner = new PostgresCalendarRulePlanner(db, db);
                foreach (var id in await db.CalendarScheduleRules.AsNoTracking().Where(r => r.IsActive).Select(r => r.Id).ToListAsync(ct))
                {
                    await planner.SyncRuleEventsAsync(id, string.Empty, ct, automatic: true);
                    db.ChangeTracker.Clear();
                }
                ok = true;
            }
            finally
            {
                db.ChangeTracker.Clear();
                await RecordAsync(() => ScheduledJobState.FinishedAsync(db, ScheduledJobState.CalendarPlanning, ok,
                    ok ? null : "The calendar could not be planned. The Sync API's log has the reason.", CancellationToken.None));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The calendar could not be planned. It's tried again in an hour.");
        }
    }

    // Recording a run never stops the planning (no db/126 yet, or the in-memory database the tests use)
    private async Task RecordAsync(Func<Task> write)
    {
        try { await write(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Couldn't record the calendar planning run: {Kind}", ex.GetType().Name);
        }
    }
}
