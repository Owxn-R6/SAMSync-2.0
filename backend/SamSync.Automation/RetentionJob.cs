using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>
/// Issue #580: the nightly "Data Retention" rule (02:30 UK). Applies the switched-on data sets of the schedule in
/// <see cref="Retention"/> to the live database, then the demo database when there is one, with the live database's settings.
/// Every switch starts off, so until an Admin turns one on it changes nothing. One audit row per run, with counts only.
/// The run is also recorded in platform.scheduled_job_state (db/126).
/// </summary>
public static class RetentionJob
{
    public static async Task<(object Summary, bool PublishedNotification)> RunAsync(PlatformDbContext db, string? demoConnection, DateTimeOffset now, CancellationToken ct)
    {
        await ScheduledJobState.StartedAsync(db, Retention.JobKey, ct);
        try
        {
            var rules = await Retention.LoadSettingsAsync(db, ct);
            var live = await Retention.RunAsync(db, rules, dryRun: false, now, ct);
            Dictionary<string, int>? demo = null;
            if (!string.IsNullOrWhiteSpace(demoConnection))
            {
                await using var demoDb = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(demoConnection).Options);
                demo = await Retention.RunAsync(demoDb, rules, dryRun: false, now, ct);
            }

            var summary = new { switchedOn = rules.Count(r => r.Value.Enabled), live, demo };
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                SourceApp = "automation",
                Action = Retention.AuditAction,
                EntitySchema = "shared",
                EntityTable = "app_settings",
                DiffJson = JsonSerializer.Serialize(summary, JsonSerializerOptions.Web),
                OccurredAt = now,
            });
            await db.SaveChangesAsync(ct);
            var changed = live.Values.Sum() + (demo?.Values.Sum() ?? 0);
            await ScheduledJobState.FinishedAsync(db, Retention.JobKey, true,
                summary.switchedOn == 0 ? "Every data set is switched off, so nothing changed." : $"{changed} records changed.", ct);
            return (summary, false);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await ScheduledJobState.FinishedAsync(db, Retention.JobKey, false, "The retention run failed. The automation engine's log has the reason.", ct);
            throw;
        }
    }
}
