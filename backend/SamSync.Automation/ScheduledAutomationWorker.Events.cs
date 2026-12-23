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

        await AppEventRecords.RaiseTimeEventsAsync(db, rules.Keys.ToHashSet(), DateOnly.FromDateTime(now.UtcDateTime), ct);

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
                if (await MayRunForEventAsync(db, rule, record, ct))
                    await RunRuleLockedAsync(rule.Id, AppEvents.Trigger, ct, record, evt.Depth);
            }
        }

        if (db.Database.IsRelational())
        {
            var before = now - KeepEvents;
            await db.AppEvents.Where(e => e.ProcessedAt != null && e.ProcessedAt < before).ExecuteDeleteAsync(ct);
        }
    }

    /// <summary>The rule's conditions match the record and it is under its hourly limit.</summary>
    private async Task<bool> MayRunForEventAsync(PlatformDbContext db, PlatformAutomationRule rule, RuleRecord record, CancellationToken ct)
    {
        try
        {
            if (!RuleFilter.Matches(RuleFilter.Read(rule.ConditionsJson), AppEvents.Fields[record.EventType], record.Values)) return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or KeyNotFoundException)
        {
            // A broken filter acts on nothing
            logger.LogWarning(ex, "Event rule {RuleId} has conditions that cannot be read; it did not run.", rule.Id);
            return false;
        }

        var hourAgo = DateTimeOffset.UtcNow.AddHours(-1);
        var recent = await db.AutomationJobRuns.CountAsync(r => r.RuleId == rule.Id && r.TriggerSource == AppEvents.Trigger && r.StartedAt > hourAgo, ct);
        if (recent < AppEvents.RunsPerHour) return true;
        // Recorded by the first event over the limit only: the record counts too, so later events find more than the limit
        if (recent == AppEvents.RunsPerHour)
        {
            var now = DateTimeOffset.UtcNow;
            db.AutomationJobRuns.Add(new PlatformAutomationJobRun
            {
                Id = Guid.NewGuid(), JobName = $"rule:{rule.Name}", TargetApp = rule.TargetApp, RuleId = rule.Id, TriggerSource = AppEvents.Trigger,
                Status = "Failed", StartedAt = now, FinishedAt = now,
                SummaryJson = JsonSerializer.Serialize(new { error = $"Ran {AppEvents.RunsPerHour} times in the last hour, the most allowed. Events are skipped until the hour has passed." }, JsonOptions)
            });
            await db.SaveChangesAsync(ct);
        }
        return false;
    }
}
