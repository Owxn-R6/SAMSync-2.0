using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

public sealed class ScheduledAutomationWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ScheduledAutomationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Initial delay so container passes health probes quickly
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunJobAsync("renewals.expiry_check", "Schedule", stoppingToken);
                await RunJobAsync("servicenow.cases", "Schedule", stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error in scheduled automation loop.");
            }

            await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
        }
    }

    public async Task<PlatformAutomationJobRun> RunJobAsync(string jobName, string triggerSource, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

        var run = new PlatformAutomationJobRun
        {
            Id = Guid.NewGuid(),
            JobName = jobName,
            TargetApp = jobName.StartsWith("orbit.", StringComparison.OrdinalIgnoreCase) ? "orbit" : "samsync",
            TriggerSource = triggerSource,
            Status = "Running",
            StartedAt = DateTimeOffset.UtcNow
        };

        db.AutomationJobRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            object summary;
            if (string.Equals(jobName, "renewals.expiry_check", StringComparison.OrdinalIgnoreCase))
            {
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                var due = await db.AccountRenewals
                    .Where(r => !r.IsExpired && r.ArchivedAt == null && r.EndDate < today)
                    .ToListAsync(ct);

                foreach (var renewal in due)
                {
                    renewal.IsExpired = true;
                    renewal.UpdatedAt = DateTimeOffset.UtcNow;
                }

                await db.SaveChangesAsync(ct);

                if (due.Count > 0)
                {
                    await bus.PublishAsync("samsync", "samsync.renewal.expired", new
                    {
                        expiredCount = due.Count,
                        title = "Expired Renewals Marked",
                        message = $"{due.Count} customer renewal(s) passed their end date and were marked expired.",
                        deepLinkUrl = "/renewals"
                    }, ct: ct);
                }

                summary = new { checkedDate = today.ToString("yyyy-MM-dd"), markedExpiredCount = due.Count };
            }
            else
            {
                var now = DateTimeOffset.UtcNow;
                var watermark = await db.SyncWatermarks.FirstOrDefaultAsync(w => w.IntegrationName == jobName, ct);
                if (watermark is null)
                {
                    watermark = new PlatformSyncWatermark
                    {
                        Id = Guid.NewGuid(),
                        IntegrationName = jobName
                    };
                    db.SyncWatermarks.Add(watermark);
                }

                watermark.RunId = run.Id.ToString("N");
                watermark.Status = "Idle";
                watermark.LastAttemptAt = now;
                watermark.LastSuccessfulSyncAt = now;
                watermark.UpdatedAt = now;
                await db.SaveChangesAsync(ct);

                summary = new { integration = jobName, watermarkUpdatedAt = now };
            }

            run.Status = "Succeeded";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.SummaryJson = JsonSerializer.Serialize(summary);
            await db.SaveChangesAsync(ct);
            return run;
        }
        catch (Exception ex)
        {
            run.Status = "Failed";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.SummaryJson = JsonSerializer.Serialize(new { error = ex.Message });
            await db.SaveChangesAsync(ct);
            return run;
        }
    }
}
