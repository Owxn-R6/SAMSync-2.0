using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Services;

/// <summary>
/// Issue #451: does "Poll all now" runs off the request. Every replica runs one; a run is claimed with FOR UPDATE SKIP LOCKED
/// so only one replica polls it. A run whose worker stopped (no heartbeat for <see cref="StaleAfter"/>) is claimed again
/// and resumes from its first unfinished data set. Polling only reads: nothing is sent to ServiceNow.
/// </summary>
public sealed class DatasetPollRunWorker(IServiceScopeFactory scopes, ILogger<DatasetPollRunWorker> logger) : BackgroundService
{
    // Longer than one engine poll can take (120 s), since the heartbeat moves only between data sets
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);
    public const int MaxAttempts = 3;
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Guid? runId = null;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
                if (!db.Database.IsRelational()) return; // tests that swap in the in-memory provider
                runId = await ClaimAsync(db, stoppingToken);
                if (runId is not null)
                {
                    await ProcessAsync(db, scope.ServiceProvider.GetRequiredService<AdminAutoEngineClient>(), runId.Value, stoppingToken);
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutting down: hand the run back so another replica picks it up now rather than after StaleAfter
                if (runId is not null) await RequeueAsync(runId.Value);
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Poll-all run {RunId} stopped unexpectedly.", runId);
                if (runId is not null) await FailAsync(runId.Value);
            }

            try { await Task.Delay(Idle, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Takes the oldest queued run, or a running one whose worker went quiet. Null when there is none to take.</summary>
    public static async Task<Guid?> ClaimAsync(PlatformDbContext db, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE platform.dataset_poll_runs
                SET status = 'running', attempts = attempts + 1, started_at = coalesce(started_at, now()), heartbeat_at = now()
                WHERE id = (
                    SELECT id FROM platform.dataset_poll_runs
                    WHERE status = 'queued' OR (status = 'running' AND heartbeat_at < now() - make_interval(secs => @stale))
                    ORDER BY created_at
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED)
                RETURNING id;
                """;
            var p = cmd.CreateParameter();
            p.ParameterName = "@stale";
            p.Value = StaleAfter.TotalSeconds;
            cmd.Parameters.Add(p);
            return await cmd.ExecuteScalarAsync(ct) is Guid id ? id : null;
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }
    }

    /// <summary>
    /// Polls a claimed run's unfinished data sets one at a time through the engine's own per-dataset poll, so its rate limit
    /// and circuit breaker apply to each; a connection that hits either is left alone for the rest of the run.
    /// </summary>
    public static async Task ProcessAsync(PlatformDbContext db, AdminAutoEngineClient autoClient, Guid runId, CancellationToken ct)
    {
        var run = await db.DatasetPollRuns.FirstAsync(r => r.Id == runId, ct);
        var items = await db.DatasetPollRunItems.Where(i => i.RunId == runId).OrderBy(i => i.Position).ToListAsync(ct);
        if (run.Attempts > MaxAttempts)
        {
            Close(run, items, "failed", $"Stopped after {MaxAttempts} tries: the worker kept stopping part-way.");
            await db.SaveChangesAsync(ct);
            return;
        }

        var ids = items.Select(i => i.DatasetId).ToList();
        var rows = (await db.ConnectionDatasets.AsNoTracking()
                .Where(d => ids.Contains(d.Id))
                .Join(db.PlatformConnections.AsNoTracking().Where(c => c.ArchivedAt == null), d => d.ConnectionId, c => c.Id,
                    (d, c) => new { d.Id, d.DatasetKey, d.IsEnabled, d.ConnectionId, ConnEnabled = c.IsEnabled, c.CircuitState, c.PlatformType })
                .ToListAsync(ct))
            .ToDictionary(r => r.Id);
        // shortcut: a resumed run forgets which connections hit their rate limit before the restart; fine for a rare restart
        var leftAlone = new Dictionary<Guid, string>();
        string? engineDown = null;

        foreach (var item in items.Where(i => i.Status is "queued" or "running"))
        {
            rows.TryGetValue(item.DatasetId, out var row);
            item.DatasetKey = row?.DatasetKey;
            item.ConnectionId = row?.ConnectionId;
            item.StartedAt = run.HeartbeatAt = DateTimeOffset.UtcNow;
            var skip = engineDown
                ?? (row is not null && leftAlone.TryGetValue(row.ConnectionId, out var why) ? why : null)
                ?? SkipReason(row?.IsEnabled, row?.ConnEnabled, row?.CircuitState, row?.PlatformType);
            if (skip is not null)
            {
                Done(item, "skipped", 0, skip);
                await db.SaveChangesAsync(ct);
                continue;
            }

            item.Status = "running";
            await db.SaveChangesAsync(ct);
            try
            {
                var json = await autoClient.PollDatasetJsonAsync(item.DatasetId, run.TriggeredBy, ct);
                var node = string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject;
                var ok = (bool?)node?["succeeded"] ?? false;
                var status = (string?)node?["status"] ?? "Unknown";
                var message = (string?)node?["message"];
                Done(item, ok ? "succeeded" : "failed", (int?)node?["polledCount"] ?? 0,
                    ok ? message : $"{status}: {message}".TrimEnd(' ', ':'));
                if ((bool?)node?["rateLimited"] == true)
                    leftAlone[row!.ConnectionId] = "Skipped: this connection reached its rate limit.";
                else if (string.Equals((string?)node?["circuitState"], "Open", StringComparison.OrdinalIgnoreCase))
                    leftAlone[row!.ConnectionId] = "Skipped: this connection's circuit breaker opened.";
            }
            catch (AdminAutoEngineHttpException ex)
            {
                Done(item, "failed", 0, $"The engine answered HTTP {ex.StatusCode}.");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // The engine can't be reached: trying the rest would only wait out the same timeout again and again
                engineDown = "Skipped: the engine could not be reached.";
                Done(item, "failed", 0, "The engine could not be reached.");
            }
            run.HeartbeatAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        Close(run, items, "finished", null);
        await db.SaveChangesAsync(ct);
    }

    public static string? SkipReason(bool? datasetEnabled, bool? connectionEnabled, string? circuitState, string? platformType) =>
        datasetEnabled is null || connectionEnabled is null ? "Skipped: data set not found."
        : datasetEnabled == false || connectionEnabled == false ? "Skipped: switched off."
        : ConnectorDatasetCatalog.IsPushOnlyPlatform(platformType) ? "Skipped: sent in by its own scheduled job, not read by the poller."
        : string.Equals(circuitState, "Open", StringComparison.OrdinalIgnoreCase) ? "Skipped: circuit breaker is open; test the connection first."
        : null;

    /// <summary>Ends a run; data sets it never reached are marked skipped.</summary>
    public static void Close(PlatformDatasetPollRun run, IEnumerable<PlatformDatasetPollRunItem> items, string status, string? error)
    {
        foreach (var item in items.Where(i => i.Status is "queued" or "running"))
            Done(item, "skipped", 0, "Not polled: the run stopped.");
        run.Status = status;
        run.ErrorMessage = error;
        run.FinishedAt = DateTimeOffset.UtcNow;
    }

    public static void Done(PlatformDatasetPollRunItem item, string status, int count, string? message)
    {
        item.Status = status;
        item.RecordCount = count;
        item.Message = message;
        item.FinishedAt = DateTimeOffset.UtcNow;
    }

    private async Task FailAsync(Guid runId)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var run = await db.DatasetPollRuns.FirstAsync(r => r.Id == runId);
            var items = await db.DatasetPollRunItems.Where(i => i.RunId == runId).ToListAsync();
            Close(run, items, "failed", "The run stopped unexpectedly; see the Admin API logs.");
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // Left running: another replica resumes it once the heartbeat goes stale
            logger.LogWarning(ex, "Could not mark poll-all run {RunId} failed.", runId);
        }
    }

    private async Task RequeueAsync(Guid runId)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            await db.DatasetPollRuns.Where(r => r.Id == runId && r.Status == "running")
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "queued"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not hand back poll-all run {RunId}; it resumes once its heartbeat goes stale.", runId);
        }
    }
}
