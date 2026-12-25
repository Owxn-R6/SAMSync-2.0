using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>Issue #30: runs event rules for the app events in platform.app_events.</summary>
public sealed partial class ScheduledAutomationWorker
{
    private const int EventBatch = 100;
    private static readonly TimeSpan KeepEvents = TimeSpan.FromDays(30);
    // ORBIT saves a reading a few times a day at most, so its readings are compared every 10 minutes, not every 15 seconds
    private DateTimeOffset _nextOrbitScan;

    public async Task DispatchAppEventsAsync(CancellationToken ct)
    {
        await using var turn = await jobLock.AcquireAsync(RunLock, wait: false, ct);
        if (turn is null) return;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var now = DateTimeOffset.UtcNow;
        var rules = (await db.AutomationRules.AsNoTracking()
                .Where(r => r.IsEnabled && !r.IsBuiltIn && r.TriggerType == AppEvents.Trigger && r.TriggerEventType != null)
                .ToListAsync(ct))
            .GroupBy(r => r.TriggerEventType!)
            .ToDictionary(g => g.Key, g => g.ToList());

        var listened = rules.Keys.ToHashSet();
        if (now < _nextOrbitScan) listened.Remove(AppEvents.OrbitHealthChanged);
        else if (listened.Contains(AppEvents.OrbitHealthChanged)) _nextOrbitScan = now.AddMinutes(10);
        await AppEventRecords.RaiseTimeEventsAsync(db, listened, DateOnly.FromDateTime(now.UtcDateTime), ct);

        var pending = await db.AppEvents.Where(e => e.ProcessedAt == null).OrderBy(e => e.CreatedAt).Take(EventBatch).ToListAsync(ct);
        var work = new List<(PlatformAppEvent Event, List<PlatformAutomationRule> Rules)>();
        foreach (var evt in pending)
        {
            evt.ProcessedAt = now;
            var listening = rules.GetValueOrDefault(evt.EventType, []).Where(r => r.Id != evt.CausedByRuleId).ToList();
            if (listening.Count == 0) continue;
            if (evt.Depth >= AppEvents.MaxDepth)
            {
                logger.LogWarning("App event {EventId} ({EventType}) came from {Depth} rule runs in a row; no more rules run for it.", evt.Id, evt.EventType, evt.Depth);
                continue;
            }
            work.Add((evt, listening));
        }
        // Claimed before any rule runs: a crash part-way loses those runs rather than sending their messages twice
        if (pending.Count > 0) await db.SaveChangesAsync(ct);

        foreach (var (evt, listening) in work)
        {
            var record = await AppEventRecords.FromEventAsync(db, evt, ct);
            foreach (var rule in listening)
            {
                if (MatchesRecord(rule, record))
                    await RunRuleLockedAsync(rule.Id, AppEvents.Trigger, ct, record, evt.Depth);
            }
        }

        if (db.Database.IsRelational())
        {
            var before = now - KeepEvents;
            await db.AppEvents.Where(e => e.ProcessedAt != null && e.ProcessedAt < before).ExecuteDeleteAsync(ct);
        }
    }

    /// <summary>The rule's conditions match the record. Its hourly limit is checked when the run starts (RuleRunLimit), as for every trigger.</summary>
    private bool MatchesRecord(PlatformAutomationRule rule, RuleRecord record)
    {
        try
        {
            return RuleFilter.Matches(RuleFilter.Read(rule.ConditionsJson), AppEvents.Fields[record.EventType], record.Values);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or KeyNotFoundException)
        {
            // A broken filter acts on nothing
            logger.LogWarning(ex, "Event rule {RuleId} has conditions that cannot be read; it did not run.", rule.Id);
            return false;
        }
    }
}
