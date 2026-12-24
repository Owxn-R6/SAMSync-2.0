using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>Issue #465: a rule runs at most its MaxRunsPerHour times in any hour, whatever starts it. A manual Run now is neither limited nor counted.</summary>
public static class RuleRunLimit
{
    public const string Manual = "Manual";
    public const string Skipped = "Skipped";

    /// <summary>
    /// Under the limit: saves <paramref name="run"/> and returns true. Over it: marks the run Skipped, saves it only if it is the
    /// first skip in the hour (so the rule's history shows it once), and returns false.
    /// </summary>
    public static async Task<bool> TryStartAsync(PlatformDbContext db, PlatformAutomationRule rule, PlatformAutomationJobRun run, CancellationToken ct)
    {
        if (run.TriggerSource == Manual)
        {
            db.AutomationJobRuns.Add(run);
            await db.SaveChangesAsync(ct);
            return true;
        }

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Counted and written under one lock per rule, in the database, so two replicas can't both take the last place
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            if (tx is not null)
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"automation:rule-runs:" + rule.Id}, 0))", ct);

            var hourAgo = DateTimeOffset.UtcNow.AddHours(-1);
            var recent = db.AutomationJobRuns.Where(r => r.RuleId == rule.Id && r.StartedAt > hourAgo && r.TriggerSource != Manual);
            var under = await recent.CountAsync(r => r.Status != Skipped, ct) < rule.MaxRunsPerHour;
            if (!under)
            {
                run.Status = Skipped;
                run.FinishedAt = run.StartedAt;
                run.SummaryJson = JsonSerializer.Serialize(new
                {
                    error = $"Ran {rule.MaxRunsPerHour} times in the last hour, the most this rule allows. Runs are skipped until the hour has passed; only the first skip is shown."
                });
            }
            if (under || !await recent.AnyAsync(r => r.Status == Skipped, ct))
            {
                db.AutomationJobRuns.Add(run);
                await db.SaveChangesAsync(ct);
            }
            if (tx is not null) await tx.CommitAsync(ct);
            return under;
        });
    }
}
