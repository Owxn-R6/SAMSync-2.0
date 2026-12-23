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
        var db = services.GetService<PlatformDbContext>();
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
        var db = services.GetService<PlatformDbContext>();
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
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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

    public sealed record PollAllItem(Guid DatasetId, string? DatasetKey, Guid? ConnectionId, bool Succeeded, string Status, int PolledCount, string Message);

    public const int MaxPollAll = 200;

    /// <summary>
    /// "Poll all now" for the data sets on screen (issue #421). One at a time through the engine's own per-dataset poll, so its
    /// rate limit and circuit breaker apply to each; a connection that hits either is left alone for the rest of the run.
    /// Polling only reads: nothing is sent to ServiceNow (outbound jobs are a separate, blocked path).
    /// </summary>
    [HttpPost("datasets/poll-all")]
    public async Task<IActionResult> PollAllDatasets([FromBody] PollAllPayload payload, CancellationToken ct)
    {
        var ids = (payload.DatasetIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return BadRequest(new { error = "datasetIds is required." });
        if (ids.Count > MaxPollAll) return BadRequest(new { error = $"At most {MaxPollAll} data sets can be polled at once." });

        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<PlatformDbContext>();
        if (db is not null && !autoClient.IsConfigured) return AutoEngineUnavailable();

        var now = DateTimeOffset.UtcNow;
        var audit = new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetsPollAll",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            DiffJson = JsonSerializer.Serialize(new { count = ids.Count, datasetIds = ids }, JsonOptions),
            OccurredAt = now,
        };
        var results = new List<PollAllItem>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                store.AuditLogs.Insert(0, audit);
                foreach (var id in ids)
                {
                    var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == id);
                    var conn = ds is null ? null : store.Connections.FirstOrDefault(c => c.Id == ds.ConnectionId && c.ArchivedAt == null);
                    var skip = SkipReason(ds?.IsEnabled, conn?.IsEnabled, conn?.CircuitState);
                    if (skip is not null)
                    {
                        results.Add(new PollAllItem(id, ds?.DatasetKey, conn?.Id, false, "Skipped", 0, skip));
                        continue;
                    }
                    var r = SimulateDemoDatasetPoll(conn!, ds!, now);
                    results.Add(new PollAllItem(id, r.DatasetKey, r.ConnectionId, r.Succeeded, r.Status, r.PolledCount, r.Message));
                }
            }
            return Ok(PollAllSummary(results));
        }

        // Saved first, so the request is on record even if the polls take a while
        db.AuditLogs.Add(audit);
        await db.SaveChangesAsync(ct);

        var rows = (await db.ConnectionDatasets.AsNoTracking()
                .Where(d => ids.Contains(d.Id))
                .Join(db.PlatformConnections.AsNoTracking().Where(c => c.ArchivedAt == null), d => d.ConnectionId, c => c.Id,
                    (d, c) => new { d.Id, d.DatasetKey, d.IsEnabled, d.ConnectionId, ConnEnabled = c.IsEnabled, c.CircuitState })
                .ToListAsync(ct))
            .ToDictionary(r => r.Id);
        var leftAlone = new Dictionary<Guid, string>();
        string? engineDown = null;

        foreach (var id in ids)
        {
            rows.TryGetValue(id, out var row);
            var skip = engineDown
                ?? (row is not null && leftAlone.TryGetValue(row.ConnectionId, out var why) ? why : null)
                ?? SkipReason(row?.IsEnabled, row?.ConnEnabled, row?.CircuitState);
            if (skip is not null)
            {
                results.Add(new PollAllItem(id, row?.DatasetKey, row?.ConnectionId, false, "Skipped", 0, skip));
                continue;
            }

            try
            {
                var json = await autoClient.PollDatasetJsonAsync(id, CurrentActor(), ct);
                var node = string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject;
                var item = new PollAllItem(id, row!.DatasetKey, row.ConnectionId,
                    (bool?)node?["succeeded"] ?? false,
                    (string?)node?["status"] ?? "Unknown",
                    (int?)node?["polledCount"] ?? 0,
                    (string?)node?["message"] ?? "");
                results.Add(item);
                if ((bool?)node?["rateLimited"] == true)
                    leftAlone[row.ConnectionId] = "Skipped: this connection reached its rate limit.";
                else if (string.Equals((string?)node?["circuitState"], "Open", StringComparison.OrdinalIgnoreCase))
                    leftAlone[row.ConnectionId] = "Skipped: this connection's circuit breaker opened.";
            }
            catch (AdminAutoEngineHttpException ex)
            {
                results.Add(new PollAllItem(id, row!.DatasetKey, row.ConnectionId, false, "Failed", 0, $"The engine answered HTTP {ex.StatusCode}."));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // The engine can't be reached: trying the rest would only wait out the same timeout again and again
                engineDown = "Skipped: the engine could not be reached.";
                results.Add(new PollAllItem(id, row!.DatasetKey, row.ConnectionId, false, "Failed", 0, "The engine could not be reached."));
            }
        }

        return Ok(PollAllSummary(results));
    }

    private static string? SkipReason(bool? datasetEnabled, bool? connectionEnabled, string? circuitState) =>
        datasetEnabled is null || connectionEnabled is null ? "Skipped: data set not found."
        : datasetEnabled == false || connectionEnabled == false ? "Skipped: switched off."
        : string.Equals(circuitState, "Open", StringComparison.OrdinalIgnoreCase) ? "Skipped: circuit breaker is open; test the connection first."
        : null;

    private static object PollAllSummary(List<PollAllItem> results) => new
    {
        requested = results.Count,
        succeeded = results.Count(r => r.Succeeded),
        failed = results.Count(r => !r.Succeeded && r.Status != "Skipped"),
        skipped = results.Count(r => r.Status == "Skipped"),
        results,
    };

    [HttpPost("{id:guid}/poll")]
    public async Task<IActionResult> PollConnection(Guid id, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<PlatformDbContext>();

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
