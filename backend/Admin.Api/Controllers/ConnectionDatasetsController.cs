using System.Text.Json;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/connections")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
[LiveDataOnly]
public sealed class ConnectionDatasetsController(IServiceProvider services) : ConnectionsControllerBase
{
    private static readonly string[] ValidDirections =
        ["Inbound", "Outbound", "Bidirectional"];

    public sealed record SaveDatasetPayload(
        string DatasetKey,
        string? DisplayName = null,
        string? Direction = null,
        int PollingIntervalMinutes = 60,
        bool IsEnabled = true,
        List<string>? SelectedFields = null,
        string? FilterConfigJson = null);

    public sealed record UpdateDatasetPayload(
        string? DisplayName = null,
        int PollingIntervalMinutes = 60,
        bool IsEnabled = true,
        List<string>? SelectedFields = null,
        string? FilterConfigJson = null);

    [HttpGet("catalog")]
    public IActionResult GetCatalog([FromQuery] string? platformType = null)
    {
        var items = string.IsNullOrWhiteSpace(platformType)
            ? ConnectorDatasetCatalog.All
            : ConnectorDatasetCatalog.GetForPlatform(platformType);

        return Ok(new { datasets = items });
    }

    // Every live connection's data sets, for the "All customers" view (issue #421)
    [HttpGet("datasets")]
    public async Task<IActionResult> ListAllDatasets(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var live = store.Connections.Where(c => c.ArchivedAt == null).Select(c => c.Id).ToHashSet();
                return Ok(new { datasets = store.ConnectionDatasets.Where(d => live.Contains(d.ConnectionId)).OrderBy(d => d.DatasetKey).Select(ToDatasetDto).ToList() });
            }
        }

        var rows = await db.ConnectionDatasets.AsNoTracking()
            .Where(d => db.PlatformConnections.Any(c => c.Id == d.ConnectionId && c.ArchivedAt == null))
            .OrderBy(d => d.DatasetKey)
            .ToListAsync(ct);
        return Ok(new { datasets = rows.Select(ToDatasetDto).ToList() });
    }

    [HttpGet("{id:guid}/datasets")]
    public async Task<IActionResult> ListDatasets(Guid id, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (!store.Connections.Any(c => c.Id == id && c.ArchivedAt == null))
                {
                    return NotFound(new { error = "Platform connection not found." });
                }

                var items = store.ConnectionDatasets
                    .Where(d => d.ConnectionId == id)
                    .OrderBy(d => d.DatasetKey)
                    .Select(ToDatasetDto)
                    .ToList();
                return Ok(new { datasets = items });
            }
        }

        if (!await db.PlatformConnections.AsNoTracking().AnyAsync(c => c.Id == id && c.ArchivedAt == null, ct))
        {
            return NotFound(new { error = "Platform connection not found." });
        }

        var rows = await db.ConnectionDatasets.AsNoTracking()
            .Where(d => d.ConnectionId == id)
            .OrderBy(d => d.DatasetKey)
            .ToListAsync(ct);

        return Ok(new { datasets = rows.Select(ToDatasetDto).ToList() });
    }

    [HttpPost("{id:guid}/datasets")]
    public async Task<IActionResult> CreateDataset(Guid id, [FromBody] SaveDatasetPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.DatasetKey))
        {
            return BadRequest(new { error = "datasetKey is required." });
        }

        if (payload.PollingIntervalMinutes < 1 || payload.PollingIntervalMinutes > 43_200)
        {
            return BadRequest(new { error = "pollingIntervalMinutes must be between 1 and 43200." });
        }

        if (!TryNormalizeJsonObject(payload.FilterConfigJson, out var filterConfigJson))
        {
            return BadRequest(new { error = "filterConfigJson must be a valid JSON object." });
        }

        var datasetKey = payload.DatasetKey.Trim();
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var conn = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (conn is null) return NotFound(new { error = "Platform connection not found." });

                if (store.ConnectionDatasets.Any(d => d.ConnectionId == id && string.Equals(d.DatasetKey, datasetKey, StringComparison.OrdinalIgnoreCase)))
                {
                    return Conflict(new { error = $"Dataset '{datasetKey}' is already configured for this connection." });
                }

                var entity = BuildDatasetEntity(conn, datasetKey, payload, filterConfigJson, now, out var dirErr);
                if (dirErr is not null) return BadRequest(new { error = dirErr });

                store.ConnectionDatasets.Add(entity!);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ConnectionDatasetCreated",
                    EntitySchema = "shared",
                    EntityTable = "connection_datasets",
                    EntityId = entity!.Id,
                    DiffJson = JsonSerializer.Serialize(new { connectionId = id, entity.DatasetKey, entity.PollingIntervalMinutes }, JsonOptions),
                    OccurredAt = now,
                });

                return Created($"/api/connections/{id}/datasets/{entity.Id}", ToDatasetDto(entity));
            }
        }

        var dbConn = await db.PlatformConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null, ct);
        if (dbConn is null) return NotFound(new { error = "Platform connection not found." });

        var duplicate = await db.ConnectionDatasets.AnyAsync(
            d => d.ConnectionId == id && d.DatasetKey.ToLower() == datasetKey.ToLower(), ct);
        if (duplicate)
        {
            return Conflict(new { error = $"Dataset '{datasetKey}' is already configured for this connection." });
        }

        var dbEntity = BuildDatasetEntity(dbConn, datasetKey, payload, filterConfigJson, now, out var dbDirErr);
        if (dbDirErr is not null) return BadRequest(new { error = dbDirErr });

        db.ConnectionDatasets.Add(dbEntity!);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetCreated",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            EntityId = dbEntity!.Id,
            DiffJson = JsonSerializer.Serialize(new { connectionId = id, dbEntity.DatasetKey, dbEntity.PollingIntervalMinutes }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Created($"/api/connections/{id}/datasets/{dbEntity.Id}", ToDatasetDto(dbEntity));
    }

    [HttpPut("datasets/{datasetId:guid}")]
    public async Task<IActionResult> UpdateDataset(Guid datasetId, [FromBody] UpdateDatasetPayload payload, CancellationToken ct)
    {
        if (payload.PollingIntervalMinutes < 1 || payload.PollingIntervalMinutes > 43_200)
        {
            return BadRequest(new { error = "pollingIntervalMinutes must be between 1 and 43200." });
        }

        if (!TryNormalizeJsonObject(payload.FilterConfigJson, out var filterConfigJson))
        {
            return BadRequest(new { error = "filterConfigJson must be a valid JSON object." });
        }

        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == datasetId);
                if (ds is null) return NotFound(new { error = "Connection dataset not found." });

                var conn = store.Connections.FirstOrDefault(c => c.Id == ds.ConnectionId);
                var selected = ConnectorDatasetCatalog.ResolveSelectedFields(conn?.PlatformType, ds.DatasetKey, payload.SelectedFields);

                if (!string.IsNullOrWhiteSpace(payload.DisplayName)) ds.DisplayName = payload.DisplayName.Trim();
                ds.PollingIntervalMinutes = payload.PollingIntervalMinutes;
                ds.IsEnabled = payload.IsEnabled;
                if (payload.SelectedFields is not null)
                {
                    ds.SelectedFieldsJson = JsonSerializer.Serialize(selected, JsonOptions);
                }
                if (payload.FilterConfigJson is not null)
                {
                    ds.FilterConfigJson = filterConfigJson;
                }
                ds.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ConnectionDatasetUpdated",
                    EntitySchema = "shared",
                    EntityTable = "connection_datasets",
                    EntityId = ds.Id,
                    DiffJson = JsonSerializer.Serialize(new { ds.DatasetKey, ds.PollingIntervalMinutes, ds.IsEnabled }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(ToDatasetDto(ds));
            }
        }

        var entity = await db.ConnectionDatasets.FirstOrDefaultAsync(d => d.Id == datasetId, ct);
        if (entity is null) return NotFound(new { error = "Connection dataset not found." });

        var parentConn = await db.PlatformConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == entity.ConnectionId, ct);
        var resolvedFields = ConnectorDatasetCatalog.ResolveSelectedFields(parentConn?.PlatformType, entity.DatasetKey, payload.SelectedFields);

        if (!string.IsNullOrWhiteSpace(payload.DisplayName)) entity.DisplayName = payload.DisplayName.Trim();
        entity.PollingIntervalMinutes = payload.PollingIntervalMinutes;
        entity.IsEnabled = payload.IsEnabled;
        if (payload.SelectedFields is not null)
        {
            entity.SelectedFieldsJson = JsonSerializer.Serialize(resolvedFields, JsonOptions);
        }
        if (payload.FilterConfigJson is not null)
        {
            entity.FilterConfigJson = filterConfigJson;
        }
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetUpdated",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.DatasetKey, entity.PollingIntervalMinutes, entity.IsEnabled }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(ToDatasetDto(entity));
    }

    [HttpDelete("datasets/{datasetId:guid}")]
    public async Task<IActionResult> DeleteDataset(Guid datasetId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == datasetId);
                if (ds is null) return NotFound(new { error = "Connection dataset not found." });
                store.ConnectionDatasets.Remove(ds);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ConnectionDatasetDeleted",
                    EntitySchema = "shared",
                    EntityTable = "connection_datasets",
                    EntityId = datasetId,
                    DiffJson = JsonSerializer.Serialize(new { ds.ConnectionId, ds.DatasetKey }, JsonOptions),
                    OccurredAt = now,
                });
                return Ok(new { removed = true, id = datasetId });
            }
        }

        var entity = await db.ConnectionDatasets.FirstOrDefaultAsync(d => d.Id == datasetId, ct);
        if (entity is null) return NotFound(new { error = "Connection dataset not found." });

        db.ConnectionDatasets.Remove(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetDeleted",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            EntityId = datasetId,
            DiffJson = JsonSerializer.Serialize(new { entity.ConnectionId, entity.DatasetKey }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { removed = true, id = datasetId });
    }

    [HttpPost("datasets/{datasetId:guid}/poll")]
    public async Task<IActionResult> PollDataset(Guid datasetId, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.PollDatasetJsonAsync(datasetId, CurrentActor(), ct),
                knownSecrets: []);
        }

        if (db is not null)
        {
            return AutoEngineUnavailable();
        }

        var now = DateTimeOffset.UtcNow;
        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == datasetId);
            if (ds is null) return NotFound(new { error = "Connection dataset not found." });

            var conn = store.Connections.FirstOrDefault(c => c.Id == ds.ConnectionId && c.ArchivedAt == null);
            if (conn is null) return NotFound(new { error = "Platform connection not found." });

            return Ok(SimulateDemoDatasetPoll(conn, ds, now));
        }
    }

    public sealed record PollAllPayload(List<Guid>? DatasetIds);

    public const int MaxPollAll = 200;

    /// <summary>
    /// "Poll all now" for the data sets on screen (issues #421, #451). Answers at once: DatasetPollRunWorker polls them one at a
    /// time in the background, in this order. Only one run at a time; asking again while one is going returns that run.
    /// Polling only reads: nothing is sent to ServiceNow (outbound jobs are a separate, blocked path).
    /// </summary>
    [HttpPost("datasets/poll-all")]
    public async Task<IActionResult> PollAllDatasets([FromBody] PollAllPayload payload, CancellationToken ct)
    {
        var ids = (payload.DatasetIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return BadRequest(new { error = "datasetIds is required." });
        if (ids.Count > MaxPollAll) return BadRequest(new { error = $"At most {MaxPollAll} data sets can be polled at once." });

        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();
        if (db is not null && !autoClient.IsConfigured) return AutoEngineUnavailable();

        var now = DateTimeOffset.UtcNow;
        var run = new PlatformDatasetPollRun { Id = Guid.NewGuid(), ActorUserId = CurrentAdminId(), TriggeredBy = CurrentActor(), CreatedAt = now };
        var items = ids.Select((id, i) => new PlatformDatasetPollRunItem { RunId = run.Id, Position = i, DatasetId = id }).ToList();
        var audit = new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = run.ActorUserId,
            SourceApp = "admin",
            Action = "ConnectionDatasetsPollAll",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            DiffJson = JsonSerializer.Serialize(new { runId = run.Id, count = ids.Count, datasetIds = ids }, JsonOptions),
            OccurredAt = now,
        };

        if (db is null)
        {
            // Local demo store: the simulated polls are instant, so the run is finished before this answers
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                store.AuditLogs.Insert(0, audit);
                foreach (var item in items)
                {
                    var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == item.DatasetId);
                    var conn = ds is null ? null : store.Connections.FirstOrDefault(c => c.Id == ds.ConnectionId && c.ArchivedAt == null);
                    (item.DatasetKey, item.ConnectionId, item.StartedAt) = (ds?.DatasetKey, conn?.Id, now);
                    var skip = DatasetPollRunWorker.SkipReason(ds?.IsEnabled, conn?.IsEnabled, conn?.CircuitState, conn?.PlatformType);
                    if (skip is not null)
                    {
                        DatasetPollRunWorker.Done(item, "skipped", 0, skip);
                        continue;
                    }
                    var r = SimulateDemoDatasetPoll(conn!, ds!, now);
                    DatasetPollRunWorker.Done(item, r.Succeeded ? "succeeded" : "failed", r.PolledCount, r.Message);
                }
                run.StartedAt = now;
                DatasetPollRunWorker.Close(run, items, "finished", null);
                store.DatasetPollRuns.Add(run);
                store.DatasetPollRunItems.AddRange(items);
            }
            return Accepted(new { alreadyRunning = false, run = PollRunView(run, items) });
        }

        if (await ActivePollRunAsync(db, ct) is { } active) return Ok(new { alreadyRunning = true, run = active });

        db.DatasetPollRuns.Add(run);
        db.DatasetPollRunItems.AddRange(items);
        db.AuditLogs.Add(audit);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Another admin (or replica) started one a moment ago: the one-active-run index refused this one
            db.ChangeTracker.Clear();
            return Ok(new { alreadyRunning = true, run = await ActivePollRunAsync(db, ct) });
        }
        return Accepted(new { alreadyRunning = false, run = PollRunView(run, items) });
    }

    /// <summary>The latest poll-all run with each data set's progress, or null when there has never been one.</summary>
    [HttpGet("datasets/poll-all")]
    public async Task<IActionResult> GetPollAll(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var last = store.DatasetPollRuns.MaxBy(r => r.CreatedAt);
                return Ok(new { run = last is null ? null : PollRunView(last, store.DatasetPollRunItems.Where(i => i.RunId == last.Id).OrderBy(i => i.Position).ToList()) });
            }
        }

        var run = await db.DatasetPollRuns.AsNoTracking().OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        return Ok(new { run = run is null ? null : await PollRunViewAsync(db, run, ct) });
    }

    private static async Task<object?> ActivePollRunAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var run = await db.DatasetPollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Status == "queued" || r.Status == "running", ct);
        return run is null ? null : await PollRunViewAsync(db, run, ct);
    }

    private static async Task<object> PollRunViewAsync(SamSyncDbContext db, PlatformDatasetPollRun run, CancellationToken ct) =>
        PollRunView(run, await db.DatasetPollRunItems.AsNoTracking().Where(i => i.RunId == run.Id).OrderBy(i => i.Position).ToListAsync(ct));

    private static object PollRunView(PlatformDatasetPollRun run, List<PlatformDatasetPollRunItem> items) => new
    {
        run.Id,
        run.Status,
        run.TriggeredBy,
        run.ErrorMessage,
        run.CreatedAt,
        run.StartedAt,
        run.FinishedAt,
        requested = items.Count,
        done = items.Count(i => i.Status is "succeeded" or "failed" or "skipped"),
        succeeded = items.Count(i => i.Status == "succeeded"),
        failed = items.Count(i => i.Status == "failed"),
        skipped = items.Count(i => i.Status == "skipped"),
        results = items.Select(i => new { i.DatasetId, i.DatasetKey, i.ConnectionId, i.Status, polledCount = i.RecordCount, i.Message, i.StartedAt, i.FinishedAt }),
    };

    [HttpPost("{id:guid}/poll")]
    public async Task<IActionResult> PollConnection(Guid id, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.PollConnectionJsonAsync(id, CurrentActor(), ct),
                knownSecrets: []);
        }

        if (db is not null)
        {
            return AutoEngineUnavailable();
        }

        var now = DateTimeOffset.UtcNow;
        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            var conn = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
            if (conn is null) return NotFound(new { error = "Platform connection not found." });

            if (!conn.IsEnabled)
            {
                return Ok(new
                {
                    connectionId = conn.Id,
                    connectionName = conn.ConnectionName,
                    platformType = conn.PlatformType,
                    succeeded = false,
                    status = "Blocked",
                    circuitState = conn.CircuitState,
                    totalPolledRecords = 0,
                    insertedCount = 0,
                    updatedCount = 0,
                    unchangedCount = 0,
                    canonicalProjectedCount = 0,
                    unmappedAccountCount = 0,
                    skippedEchoCount = 0,
                    datasets = Array.Empty<object>(),
                    message = "Connection is disabled.",
                    polledAt = now.ToString("O"),
                });
            }

            var enabledDatasets = store.ConnectionDatasets
                .Where(d => d.ConnectionId == conn.Id && d.IsEnabled)
                .OrderBy(d => d.DatasetKey)
                .ToList();

            var datasetResults = enabledDatasets
                .Select(ds => SimulateDemoDatasetPoll(conn, ds, now))
                .ToList();

            return Ok(new
            {
                connectionId = conn.Id,
                connectionName = conn.ConnectionName,
                platformType = conn.PlatformType,
                succeeded = true,
                status = "Succeeded",
                circuitState = conn.CircuitState,
                totalPolledRecords = datasetResults.Sum(r => r.PolledCount),
                insertedCount = datasetResults.Sum(r => r.InsertedCount),
                updatedCount = datasetResults.Sum(r => r.UpdatedCount),
                unchangedCount = datasetResults.Sum(r => r.UnchangedCount),
                canonicalProjectedCount = datasetResults.Sum(r => r.CanonicalProjectedCount),
                unmappedAccountCount = 0,
                skippedEchoCount = 0,
                datasets = datasetResults,
                message = datasetResults.Count == 0
                    ? "No enabled datasets configured for this connection."
                    : $"Polled {datasetResults.Count} dataset(s) on '{conn.ConnectionName}' (demo mode).",
                polledAt = now.ToString("O"),
            });
        }
    }

    private sealed record DemoDatasetPollResult(
        Guid DatasetId,
        Guid ConnectionId,
        string PlatformType,
        string DatasetKey,
        bool Succeeded,
        string Status,
        int? HttpStatusCode,
        int PolledCount,
        int InsertedCount,
        int UpdatedCount,
        int UnchangedCount,
        int CanonicalProjectedCount,
        int UnmappedAccountCount,
        int SkippedEchoCount,
        string? NextWatermark,
        string CircuitState,
        bool BlockedBySsrf,
        bool RateLimited,
        string Message,
        string PolledAt);

    private static DemoDatasetPollResult SimulateDemoDatasetPoll(
        SharedPlatformConnection conn,
        SharedConnectionDataset ds,
        DateTimeOffset now)
    {
        ds.LastPolledAt = now;
        ds.LastPollStatus = "Succeeded";
        ds.LastRecordCount = 5;
        ds.LastError = null;
        ds.LastWatermark = now.ToString("yyyy-MM-dd HH:mm:ss");
        ds.UpdatedAt = now;

        return new DemoDatasetPollResult(
            DatasetId: ds.Id,
            ConnectionId: conn.Id,
            PlatformType: conn.PlatformType,
            DatasetKey: ds.DatasetKey,
            Succeeded: true,
            Status: "Succeeded",
            HttpStatusCode: 200,
            PolledCount: 5,
            InsertedCount: 2,
            UpdatedCount: 1,
            UnchangedCount: 2,
            CanonicalProjectedCount: 3,
            UnmappedAccountCount: 0,
            SkippedEchoCount: 0,
            NextWatermark: ds.LastWatermark,
            CircuitState: conn.CircuitState,
            BlockedBySsrf: false,
            RateLimited: false,
            Message: $"Demo poll completed for {conn.PlatformType}/{ds.DatasetKey}.",
            PolledAt: now.ToString("O"));
    }

    /// <summary>
    /// The connector type's catalog data sets for a new connection (issue #420), minus any key the same customer already has
    /// on another connection of that type, so the two would not poll the same records twice. Two-way ones start read-only.
    /// </summary>
    internal static (List<SharedConnectionDataset> Created, List<string> Skipped) BuildDefaultDatasets(
        SharedPlatformConnection conn, IEnumerable<string> existingKeys, DateTimeOffset now)
    {
        var existing = new HashSet<string>(existingKeys, StringComparer.OrdinalIgnoreCase);
        var created = new List<SharedConnectionDataset>();
        var skipped = new List<string>();
        foreach (var def in ConnectorDatasetCatalog.GetForPlatform(conn.PlatformType))
        {
            if (!existing.Add(def.DatasetKey))
            {
                skipped.Add(def.DatasetKey);
                continue;
            }
            var entity = BuildDatasetEntity(conn, def.DatasetKey, new SaveDatasetPayload(def.DatasetKey), "{}", now, out _);
            if (entity is not null) created.Add(entity);
        }
        return (created, skipped);
    }

    internal static SharedAuditLog DefaultDatasetCreatedAudit(SharedConnectionDataset d, Guid? actor, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ActorUserId = actor,
        SourceApp = "admin",
        Action = "ConnectionDatasetCreated",
        EntitySchema = "shared",
        EntityTable = "connection_datasets",
        EntityId = d.Id,
        DiffJson = JsonSerializer.Serialize(new { connectionId = d.ConnectionId, d.DatasetKey, d.PollingIntervalMinutes, defaultSet = true }, JsonOptions),
        OccurredAt = now,
    };

    private static SharedConnectionDataset? BuildDatasetEntity(
        SharedPlatformConnection conn,
        string datasetKey,
        SaveDatasetPayload payload,
        string filterConfigJson,
        DateTimeOffset now,
        out string? error)
    {
        error = null;
        var def = ConnectorDatasetCatalog.Find(conn.PlatformType, datasetKey);
        var direction = def?.Direction;
        // A two-way dataset (e.g. ServiceNow cases) is added read-only unless write-back is asked for by name,
        // so adding it to pull data can never start writing SAMSync's records into the other system.
        // KEEP IN STEP with readOnlyByDefault in admin-frontend/src/pages/connectionDirection.ts
        if (string.Equals(direction, "Bidirectional", StringComparison.OrdinalIgnoreCase))
        {
            direction = string.Equals(payload.Direction?.Trim(), "Bidirectional", StringComparison.OrdinalIgnoreCase)
                ? "Bidirectional"
                : "Inbound";
        }
        if (direction is null)
        {
            var rawDir = string.IsNullOrWhiteSpace(payload.Direction) ? "Inbound" : payload.Direction.Trim();
            direction = ValidDirections.FirstOrDefault(d => string.Equals(d, rawDir, StringComparison.OrdinalIgnoreCase));
            if (direction is null)
            {
                error = "direction must be Inbound, Outbound, or Bidirectional.";
                return null;
            }
        }

        var (targetSchema, targetTable) = ConnectorDatasetCatalog.ResolveTarget(conn.PlatformType, datasetKey);
        var selectedFields = ConnectorDatasetCatalog.ResolveSelectedFields(conn.PlatformType, datasetKey, payload.SelectedFields);

        return new SharedConnectionDataset
        {
            Id = Guid.NewGuid(),
            ConnectionId = conn.Id,
            DatasetKey = def?.DatasetKey ?? datasetKey,
            DisplayName = !string.IsNullOrWhiteSpace(payload.DisplayName)
                ? payload.DisplayName.Trim()
                : (def?.DisplayName ?? datasetKey),
            Direction = direction,
            TargetSchema = targetSchema,
            TargetTable = targetTable,
            PollingIntervalMinutes = payload.PollingIntervalMinutes,
            IsEnabled = payload.IsEnabled,
            SelectedFieldsJson = JsonSerializer.Serialize(selectedFields, JsonOptions),
            FilterConfigJson = filterConfigJson,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private static object ToDatasetDto(SharedConnectionDataset d)
    {
        List<string> selectedFields;
        try
        {
            selectedFields = JsonSerializer.Deserialize<List<string>>(d.SelectedFieldsJson, JsonOptions) ?? [];
        }
        catch
        {
            selectedFields = [];
        }

        return new
        {
            id = d.Id,
            connectionId = d.ConnectionId,
            datasetKey = d.DatasetKey,
            displayName = d.DisplayName,
            direction = d.Direction,
            targetSchema = d.TargetSchema,
            targetTable = d.TargetTable,
            pollingIntervalMinutes = d.PollingIntervalMinutes,
            isEnabled = d.IsEnabled,
            selectedFields,
            filterConfigJson = d.FilterConfigJson,
            lastWatermark = d.LastWatermark,
            lastPolledAt = d.LastPolledAt?.ToString("O"),
            lastPollStatus = d.LastPollStatus,
            lastRecordCount = d.LastRecordCount,
            lastError = d.LastError,
            createdAt = d.CreatedAt.ToString("O"),
            updatedAt = d.UpdatedAt.ToString("O"),
        };
    }
}
