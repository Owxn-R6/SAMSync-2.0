using System.Data.Common;
using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #565: every job that runs on a timer, when it last ran and how it went, and Run now. Each job is started the way its
/// schedule starts it, under the same lock, so a Run now while it is running answers 409 rather than running it twice:
/// - ORBIT's stored-readings pass and Sync's calendar planning: an ask in platform.scheduled_job_state (db/126) the app takes within a minute
/// - scheduled automation rules (escalations, digests, alerts and the rest): the automation engine's own Run now
/// - the Container Apps jobs (connector poller with the demo feed, Flexera cases, Flexera release notes): started in Azure
/// Errors say what failed in our own words, never the exception's or another service's text, which could name a customer.
/// </summary>
[ApiController]
[Route("api/scheduled-jobs")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class ScheduledJobsController(
    IServiceProvider services,
    AdminAutoEngineClient autoClient,
    IContainerAppJobs containerJobs,
    ILogger<ScheduledJobsController> logger) : ControllerBase
{
    public const string AuditAction = "ScheduledJobRunRequested", RulePrefix = "rule:";

    public sealed record JobView(
        string Key, string Name, string Owner, string Schedule, string Description,
        DateTimeOffset? LastRunAt, string? LastResult, string? LastMessage, DateTimeOffset? NextRunAt,
        bool Running, string? CannotRun);

    private sealed record InApp(string Key, string Name, string Owner, string Schedule, string Description, string StartsIn);
    private sealed record ContainerJob(string Key, string JobName, string Name, string Schedule, string Description);

    private static readonly InApp[] InAppJobs =
    [
        new(ScheduledJobState.OrbitStoredReadings, "Health scores", "ORBIT", "Every 15 minutes",
            "Scores the newest Snow Atlas readings for live and demo customers, then raises cases for new problems if automatic raising is on.", "ORBIT starts it within a minute."),
        new(ScheduledJobState.CalendarPlanning, "Calendar planning", "Sync", "Every hour",
            "Plans review meetings from the calendar rules for live customers.", "Sync starts it within a minute."),
    ];

    private static readonly ContainerJob[] ContainerJobs =
    [
        new("job:connector-poller", "connector-poller", "Connector polling", "Every 5 minutes",
            "Reads the data sets that are due from the connected platforms, processes queued outbound changes, and refreshes the demo customers' made-up feed (demo database only)."),
        new("job:flexera-cases", "flexera-cases", "Flexera cases", "Every 30 minutes", "Reads the Flexera support cases."),
        new("job:flexera-release-notes", "flexera-release-notes", "Flexera release notes", "Daily at 05:30 UTC", "Reads Flexera's release notes."),
    ];

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The scheduled jobs need the database." });

        var jobs = new List<JobView>();
        var states = await QueryAsync(db, "SELECT job_key, last_started_at, last_status, last_message, run_requested_at FROM platform.scheduled_job_state", [],
            r => (Key: r.GetString(0), Started: Time(r, 1), Status: Text(r, 2), Message: Text(r, 3), Asked: Time(r, 4)), ct);
        foreach (var job in InAppJobs)
        {
            var s = states.FirstOrDefault(x => x.Key == job.Key);
            var running = s.Status == "running" && s.Started > DateTimeOffset.UtcNow.AddHours(-1);
            var waiting = s.Asked > DateTimeOffset.UtcNow.AddHours(-1);
            jobs.Add(new(job.Key, job.Name, job.Owner, job.Schedule, job.Description, s.Started, Result(s.Status),
                waiting && !running ? $"Run now asked. {job.StartsIn}" : s.Message, null, running || waiting, null));
        }

        foreach (var rule in await RulesAsync(db, null, ct))
        {
            var next = rule.Cron is null ? (rule.LastRunAt ?? DateTimeOffset.UtcNow).AddMinutes(Math.Max(1, rule.IntervalMinutes)) : (DateTimeOffset?)null;
            jobs.Add(new(RulePrefix + rule.Id, rule.Name, "Automation", rule.Cron is null ? Every(rule.IntervalMinutes) : $"Cron {rule.Cron} (UK time)",
                rule.BuiltIn ? "A built-in automation rule." : "An automation rule.", rule.LastRunAt, rule.LastStatus, null, next, rule.Running,
                autoClient.IsConfigured ? null : "The automation engine isn't connected here."));
        }

        foreach (var job in ContainerJobs)
        {
            JobExecution? last = null;
            string? message = null;
            if (containerJobs.IsConfigured)
            {
                try { last = await containerJobs.LatestAsync(job.JobName, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Couldn't read the runs of the {Job} job: {Kind}", job.JobName, ex.GetType().Name);
                    message = "Couldn't read its runs from Azure.";
                }
            }
            jobs.Add(new(job.Key, job.Name, "Azure job", job.Schedule, job.Description, last?.StartedAt, last?.Status, message, null, last?.Running == true,
                containerJobs.IsConfigured ? null : "Runs only in Azure."));
        }
        return Ok(jobs);
    }

    [HttpPost("{key}/run")]
    public async Task<IActionResult> Run(string key, CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The scheduled jobs need the database." });

        if (InAppJobs.FirstOrDefault(j => j.Key == key) is { } inApp)
        {
            if (!await ScheduledJobState.RequestAsync(db, inApp.Key, CurrentAdminId(), ct)) return AlreadyRunning();
            await AuditAsync(db, key, ct);
            return Accepted(new { message = $"Asked. {inApp.StartsIn}" });
        }

        if (key.StartsWith(RulePrefix, StringComparison.Ordinal) && Guid.TryParse(key[RulePrefix.Length..], out var ruleId))
        {
            if ((await RulesAsync(db, ruleId, ct)).FirstOrDefault() is not { } rule) return NotFound(new { error = "That scheduled job wasn't found." });
            if (rule.Running) return AlreadyRunning();
            if (!autoClient.IsConfigured)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The automation engine isn't connected here." });
            await AuditAsync(db, key, ct);
            string status;
            try
            {
                using var doc = JsonDocument.Parse(await autoClient.RunRuleJsonAsync(ruleId, ct) ?? "{}");
                status = doc.RootElement.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "Finished";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("The automation engine didn't run rule {RuleId}: {Kind}", ruleId, ex.GetType().Name);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = "The automation engine didn't run it. Its log has the reason." });
            }
            // A failed run's own error stays on the Automation page, which shows it to Admins as before
            return Ok(new { message = status == "Failed" ? "It ran and failed. The Automation page has the details." : $"It ran: {status}." });
        }

        if (ContainerJobs.FirstOrDefault(j => j.Key == key) is { } job)
        {
            if (!containerJobs.IsConfigured) return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "This job runs only in Azure." });
            try
            {
                if ((await containerJobs.LatestAsync(job.JobName, ct))?.Running == true) return AlreadyRunning();
                await containerJobs.StartAsync(job.JobName, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Couldn't start the {Job} job: {Kind}", job.JobName, ex.GetType().Name);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = "Azure didn't start it. The admin console's log has the reason." });
            }
            await AuditAsync(db, key, ct);
            return Accepted(new { message = "Started in Azure. Its result shows here when it finishes." });
        }

        return NotFound(new { error = "That scheduled job wasn't found." });
    }

    private ConflictObjectResult AlreadyRunning() => Conflict(new { error = "It's already running, or a run is about to start." });

    private sealed record Rule(Guid Id, string Name, bool BuiltIn, int IntervalMinutes, string? Cron, DateTimeOffset? LastRunAt, string? LastStatus, bool Running);

    // Enabled schedule rules only: a rule someone switched off stays off. Running is a run of it started in the last hour and not finished
    private static Task<List<Rule>> RulesAsync(PlatformDbContext db, Guid? id, CancellationToken ct) =>
        QueryAsync(db, """
            SELECT r.id, r.name, r.is_built_in, r.schedule_interval_minutes, r.schedule_cron, r.last_run_at, r.last_run_status,
                   EXISTS (SELECT 1 FROM platform.automation_job_runs j WHERE j.rule_id = r.id AND j.status = 'Running' AND j.started_at > now() - interval '1 hour')
            FROM platform.automation_rules r
            WHERE r.is_enabled AND r.trigger_type = 'Schedule' AND (@id IS NULL OR r.id = @id)
            ORDER BY r.is_built_in DESC, r.name
            """, [("id", id)],
            r => new Rule(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.GetInt32(3), Text(r, 4) is { Length: > 0 } cron ? cron : null, Time(r, 5), Text(r, 6), r.GetBoolean(7)), ct);

    private static async Task<List<T>> QueryAsync<T>(PlatformDbContext db, string sql, (string Name, object? Value)[] args, Func<DbDataReader, T> read, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
        {
            var p = new Npgsql.NpgsqlParameter(name, NpgsqlTypes.NpgsqlDbType.Uuid) { Value = value ?? DBNull.Value };
            cmd.Parameters.Add(p);
        }
        var rows = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(read(reader));
        return rows;
    }

    private static string? Text(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset? Time(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
    private static string? Result(string? status) => status switch { "running" => "Running", "succeeded" => "Succeeded", "failed" => "Failed", _ => null };
    private static string Every(int minutes) => minutes switch
    {
        < 60 => $"Every {minutes} minutes",
        60 => "Every hour",
        1440 => "Every day",
        10080 => "Every week",
        _ when minutes % 60 == 0 => $"Every {minutes / 60} hours",
        _ => $"Every {minutes} minutes",
    };

    private Guid? CurrentAdminId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private async Task AuditAsync(PlatformDbContext db, string key, CancellationToken ct)
    {
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = AuditAction,
            EntitySchema = "platform",
            EntityTable = "scheduled_job_state",
            DiffJson = JsonSerializer.Serialize(new { job = key }),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
