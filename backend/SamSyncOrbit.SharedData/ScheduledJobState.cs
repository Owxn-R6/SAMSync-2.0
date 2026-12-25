using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #565: platform.scheduled_job_state (db/126), for the timed jobs that run inside an app. The admin console's Run now asks
/// (<see cref="RequestAsync"/>), the owning app takes the ask (<see cref="TakeRequestAsync"/>) and runs the job as its timer does,
/// and each run records when it started and how it went. KEEP IN STEP with orbit/src/Orbit.Web/ScheduledJob.cs.
/// </summary>
public static class ScheduledJobState
{
    public const string CalendarPlanning = "samsync.calendar-planning", OrbitStoredReadings = "orbit.stored-readings";

    /// <summary>False when the job is running now or a run is already waiting. A run or ask over an hour old counts as gone.</summary>
    public static async Task<bool> RequestAsync(DbContext db, string job, Guid? by, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO platform.scheduled_job_state AS s (job_key, run_requested_at, run_requested_by) VALUES ({job}, now(), {by})
            ON CONFLICT (job_key) DO UPDATE SET run_requested_at = now(), run_requested_by = EXCLUDED.run_requested_by
            WHERE (s.run_requested_at IS NULL OR s.run_requested_at < now() - interval '1 hour')
              AND NOT (s.last_status = 'running' AND s.last_started_at > now() - interval '1 hour')
            """, ct) > 0;

    /// <summary>True once per ask: the ask is cleared as it is taken, so two copies of the app never both run it.</summary>
    public static async Task<bool> TakeRequestAsync(DbContext db, string job, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync(
            $"UPDATE platform.scheduled_job_state SET run_requested_at = NULL WHERE job_key = {job} AND run_requested_at IS NOT NULL", ct) > 0;

    public static Task StartedAsync(DbContext db, string job, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO platform.scheduled_job_state AS s (job_key, last_started_at, last_status) VALUES ({job}, now(), 'running')
            ON CONFLICT (job_key) DO UPDATE SET last_started_at = now(), last_finished_at = NULL, last_status = 'running', last_message = NULL
            """, ct);

    /// <param name="message">Shown to Admins: never an error's own text, which could name a customer.</param>
    public static Task FinishedAsync(DbContext db, string job, bool ok, string? message, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            UPDATE platform.scheduled_job_state SET last_finished_at = now(), last_status = {(ok ? "succeeded" : "failed")}, last_message = {message}
            WHERE job_key = {job}
            """, ct);
}
