using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;


namespace SamSync.Automation;

/// <summary>Inbound reads: polls by connection, dataset or schedule, and records a push-only job sent in, all saved the same way.</summary>
public sealed class ConnectorPoller(ConnectorSyncSupport support, ConnectorUpsertPipeline upsertPipeline, IJobLock jobLock)
{
    /// <summary>
    /// Saves records a push-only job read (see PushOnlyPlatforms) through the same pipeline and bookkeeping as a poll:
    /// staging in connector_records, projection, the dataset's last status, and the connection's failure count and circuit.
    /// A failed run (Succeeded false) is recorded as a failed poll, so the Connections tab shows it.
    /// </summary>
    public async Task<PushedRecordsResult> IngestPushedAsync(PushedRecordsRequest request, CancellationToken ct = default)
    {
        if (!ConnectorSyncWorker.IsPushOnlyPlatform(request.PlatformType))
        {
            return new PushedRecordsResult(400, "Only push-only platforms can send records in.", null);
        }
        if (string.IsNullOrWhiteSpace(request.DatasetKey))
        {
            return new PushedRecordsResult(400, "datasetKey is required.", null);
        }

        var records = request.Records ?? [];
        if (records.Count > ConnectorSyncWorker.MaxPushedRecords)
        {
            return new PushedRecordsResult(413, $"At most {ConnectorSyncWorker.MaxPushedRecords} records can be sent at once.", null);
        }
        if (records.Any(r => string.IsNullOrWhiteSpace(r.ExternalId) || r.ExternalId.Length > 256 ||
                             string.IsNullOrWhiteSpace(r.PayloadJson) || r.PayloadJson.Length > ConnectorSyncWorker.MaxPushedPayloadChars))
        {
            return new PushedRecordsResult(400, "Every record needs an externalId (at most 256 characters) and a payloadJson (at most 256 KB).", null);
        }

        foreach (var r in records)
        {
            try
            {
                using var doc = JsonDocument.Parse(r.PayloadJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return new PushedRecordsResult(400, "Every payloadJson must be a JSON object.", null);
                }
            }
            catch (JsonException)
            {
                return new PushedRecordsResult(400, "Every payloadJson must be a JSON object.", null);
            }
        }

        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        var platform = request.PlatformType.Trim();
        var candidates = await db.PlatformConnections
            .Where(c => c.PlatformType == platform && c.IsEnabled && c.ArchivedAt == null)
            .ToListAsync(ct);
        if (request.ConnectionId.HasValue)
        {
            candidates = candidates.Where(c => c.Id == request.ConnectionId.Value).ToList();
        }
        if (candidates.Count != 1)
        {
            return new PushedRecordsResult(
                candidates.Count == 0 ? 404 : 409,
                candidates.Count == 0
                    ? $"No enabled {platform} connection was found."
                    : $"{candidates.Count} enabled {platform} connections were found; send connectionId.",
                null);
        }

        var conn = candidates[0];
        var datasetKey = request.DatasetKey.Trim();
        var dataset = await db.ConnectionDatasets
            .FirstOrDefaultAsync(d => d.ConnectionId == conn.Id && d.DatasetKey == datasetKey && d.IsEnabled, ct);
        if (dataset is null)
        {
            return new PushedRecordsResult(404, $"The {platform} connection has no enabled '{datasetKey}' dataset.", null);
        }

        var pollResult = new ConnectorPollResult(
            Succeeded: request.Succeeded,
            Records: request.Succeeded
                ? records.Select(r => new ConnectorPolledRecord(r.ExternalId.Trim(), r.PayloadJson, r.SourceUpdatedAt)).ToList()
                : [],
            NextWatermark: dataset.LastWatermark,
            HttpStatusCode: request.Succeeded ? 200 : null,
            Message: Truncate(request.Message, 1000));

        var result = await CompletePollAsync(db, bus, conn, dataset, pollResult, null, request.TriggeredBy ?? "PushedJob", support.Time.GetUtcNow(), ct);
        return new PushedRecordsResult(200, null, result);
    }

    private static string? Truncate(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];

    public async Task<ConnectionPollResponse?> PollConnectionAsync(
        Guid connectionId,
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        var conn = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId && c.ArchivedAt == null, ct);
        if (conn is null)
        {
            return null;
        }

        var now = support.Time.GetUtcNow();
        if (!conn.IsEnabled)
        {
            return new ConnectionPollResponse(
                conn.Id, conn.ConnectionName, conn.PlatformType, false, "Blocked", conn.CircuitState,
                0, 0, 0, 0, 0, 0, 0, [], "Connection is disabled.", now);
        }

        if (ConnectorSyncSupport.IsCircuitBlocking(conn, now))
        {
            return new ConnectionPollResponse(
                conn.Id, conn.ConnectionName, conn.PlatformType, false, "Blocked", conn.CircuitState,
                0, 0, 0, 0, 0, 0, 0, [], "Connection circuit is Open; it retries after 30 minutes, or run Force Test to verify recovery.", now);
        }

        var datasets = await db.ConnectionDatasets
            .Where(d => d.ConnectionId == conn.Id && d.IsEnabled)
            .OrderBy(d => d.DatasetKey)
            .ToListAsync(ct);

        if (datasets.Count == 0)
        {
            return new ConnectionPollResponse(
                conn.Id, conn.ConnectionName, conn.PlatformType, true, "Succeeded", conn.CircuitState,
                0, 0, 0, 0, 0, 0, 0, [], "No enabled datasets configured for this connection.", now);
        }

        var datasetResults = new List<DatasetPollResultDto>(datasets.Count);
        var countedFailures = new HashSet<Guid>();
        foreach (var ds in datasets)
        {
            if (ConnectorSyncSupport.IsCircuitBlocking(conn, support.Time.GetUtcNow()))
            {
                datasetResults.Add(new DatasetPollResultDto(
                    ds.Id, conn.Id, conn.PlatformType, ds.DatasetKey,
                    false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, ds.LastWatermark,
                    conn.CircuitState, false, false, "Skipped: connection circuit opened during poll.", support.Time.GetUtcNow()));
                continue;
            }

            var res = await PollDatasetInternalAsync(db, secretStore, bus, conn, ds, triggeredBy, ct, countedFailures);
            datasetResults.Add(res);
        }

        var allOk = datasetResults.All(r => r.Succeeded);
        var anyBlocked = datasetResults.Any(r => r.Status == "Blocked");
        var status = allOk ? "Succeeded" : (anyBlocked ? "Blocked" : "Failed");

        return new ConnectionPollResponse(
            ConnectionId: conn.Id,
            ConnectionName: conn.ConnectionName,
            PlatformType: conn.PlatformType,
            Succeeded: allOk,
            Status: status,
            CircuitState: conn.CircuitState,
            TotalPolledRecords: datasetResults.Sum(r => r.PolledCount),
            InsertedCount: datasetResults.Sum(r => r.InsertedCount),
            UpdatedCount: datasetResults.Sum(r => r.UpdatedCount),
            UnchangedCount: datasetResults.Sum(r => r.UnchangedCount),
            CanonicalProjectedCount: datasetResults.Sum(r => r.CanonicalProjectedCount),
            UnmappedAccountCount: datasetResults.Sum(r => r.UnmappedAccountCount),
            SkippedEchoCount: datasetResults.Sum(r => r.SkippedEchoCount),
            Datasets: datasetResults,
            Message: $"Polled {datasetResults.Count} dataset(s) on '{conn.ConnectionName}'.",
            PolledAt: support.Time.GetUtcNow());
    }

    public async Task<DatasetPollResultDto?> PollDatasetAsync(
        Guid datasetId,
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        var dataset = await db.ConnectionDatasets
            .FirstOrDefaultAsync(d => d.Id == datasetId, ct);
        if (dataset is null)
        {
            return null;
        }

        var conn = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == dataset.ConnectionId && c.ArchivedAt == null, ct);
        if (conn is null)
        {
            return null;
        }

        if (!conn.IsEnabled || !dataset.IsEnabled)
        {
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, "Connection or dataset is disabled.", support.Time.GetUtcNow());
        }

        if (ConnectorSyncSupport.IsCircuitBlocking(conn, support.Time.GetUtcNow()))
        {
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, "Connection circuit is Open; it retries after 30 minutes, or run Force Test to verify recovery.", support.Time.GetUtcNow());
        }

        return await PollDatasetInternalAsync(db, secretStore, bus, conn, dataset, triggeredBy, ct);
    }

    public async Task<PollDueResponse> PollDueAsync(
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        // A run that outlasts the poller job's curl carries on, and the retry finds it still busy: one run at a time, so no
        // dataset is read twice at once.
        await using var turn = await jobLock.AcquireAsync("automation:poll-due", wait: false, ct);
        if (turn is null)
        {
            return new PollDueResponse(support.Time.GetUtcNow(), 0, 0, 0, 0, []);
        }

        return await PollDueLockedAsync(triggeredBy, ct);
    }

    private async Task<PollDueResponse> PollDueLockedAsync(string? triggeredBy, CancellationToken ct)
    {
        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        var now = support.Time.GetUtcNow();
        var connections = await db.PlatformConnections
            .Where(c => c.IsEnabled && c.ArchivedAt == null)
            .OrderBy(c => c.PlatformType)
            .ThenBy(c => c.ConnectionName)
            .ToListAsync(ct);

        var connMap = connections.ToDictionary(c => c.Id);
        var connIds = connMap.Keys.ToList();

        var datasets = await db.ConnectionDatasets
            .Where(d => d.IsEnabled && connIds.Contains(d.ConnectionId))
            // Never-read datasets first: PostgreSQL would otherwise sort their empty LastPolledAt last.
            .OrderBy(d => d.LastPolledAt == null ? 0 : 1)
            .ThenBy(d => d.LastPolledAt)
            .ThenBy(d => d.DatasetKey)
            .ToListAsync(ct);

        var results = new List<DatasetPollResultDto>();
        var countedFailures = new HashSet<Guid>();

        foreach (var ds in datasets)
        {
            if (!connMap.TryGetValue(ds.ConnectionId, out var conn)) continue;
            if (ConnectorSyncWorker.IsPushOnlyPlatform(conn.PlatformType)) continue;
            // A retired platform's connection may still be in the table: never polled
            if (support.AdapterRegistry.Resolve(conn.PlatformType) is null) continue;

            var intervalMinutes = Math.Clamp(ds.PollingIntervalMinutes, 1, 43_200);
            var isDue = !ds.LastPolledAt.HasValue || ds.LastPolledAt.Value.AddMinutes(intervalMinutes) <= now;
            if (!isDue) continue;

            if (ConnectorSyncSupport.IsCircuitBlocking(conn, support.Time.GetUtcNow()))
            {
                results.Add(new DatasetPollResultDto(
                    ds.Id, conn.Id, conn.PlatformType, ds.DatasetKey,
                    false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, ds.LastWatermark,
                    conn.CircuitState, false, false, "Skipped: connection circuit breaker is Open.", support.Time.GetUtcNow()));
                continue;
            }

            var res = await PollDatasetInternalAsync(db, secretStore, bus, conn, ds, triggeredBy ?? "ScheduledPoller", ct, countedFailures);
            results.Add(res);
        }

        return new PollDueResponse(
            CheckedAt: now,
            DueDatasetCount: results.Count,
            SucceededCount: results.Count(r => r.Status == "Succeeded"),
            FailedCount: results.Count(r => r.Status == "Failed"),
            BlockedCount: results.Count(r => r.Status == "Blocked"),
            Results: results);
    }

    private async Task<DatasetPollResultDto> PollDatasetInternalAsync(
        SamSyncDbContext db,
        IConnectorSecretStore secretStore,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        SharedConnectionDataset dataset,
        string? triggeredBy,
        CancellationToken ct,
        HashSet<Guid>? countedFailures = null)
    {
        var now = support.Time.GetUtcNow();

        if (ConnectorSyncWorker.IsPushOnlyPlatform(conn.PlatformType))
        {
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false,
                $"{conn.PlatformType} data is sent in by its own scheduled job, not read by the poller.", now);
        }

        var adapter = support.AdapterRegistry.Resolve(conn.PlatformType);
        if (adapter is null)
        {
            // Blocked, not failed: a retired platform mustn't count towards the circuit breaker or raise an alert
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, $"Sync no longer reads '{conn.PlatformType}' connections. Switch it off or archive it.", now);
        }

        if (!await support.TryAcquireRateLimitAsync(db, conn, ct))
        {
            var rateMsg = $"Local rate limit exceeded ({Math.Clamp(conn.RateLimitRpm, 1, 6000)} RPM).";
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                Succeeded: false, Status: "Blocked", HttpStatusCode: 429,
                0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, BlockedBySsrf: false, RateLimited: true,
                Message: rateMsg, PolledAt: now);
        }

        ConnectorCredentials? creds = null;
        try
        {
            creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var err = support.ScrubMessage($"Failed to load connector credentials: {ex.Message}", null);
            await FailDatasetPollAsync(db, bus, conn, dataset, err, blockedBySsrf: false, creds: null, now, ct, countedFailures);
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Failed", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, err, now);
        }

        var ctx = support.BuildContext(conn, creds);
        var selectedFields = ParseSelectedFields(dataset.SelectedFieldsJson);
        var pollRequest = new ConnectorPollRequest(
            DatasetKey: dataset.DatasetKey,
            SelectedFields: selectedFields,
            Watermark: dataset.LastWatermark,
            FilterConfigJson: dataset.FilterConfigJson);

        // ServiceNow accounts and contacts are read from the cases out: exactly the records the cases point at (ServiceNowCaseScope).
        var scopedIds = string.Equals(conn.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase)
            ? await ServiceNowCaseScope.SysIdsAsync(db, conn.Id, dataset.DatasetKey, now, ct)
            : null;

        ConnectorPollResult pollResult;
        try
        {
            pollResult = scopedIds is null
                ? await adapter.PollDatasetAsync(ctx, pollRequest, ct)
                : await PollBySysIdsAsync(adapter, ctx, pollRequest, scopedIds, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            pollResult = new ConnectorPollResult(
                Succeeded: false,
                Records: [],
                NextWatermark: dataset.LastWatermark,
                HttpStatusCode: null,
                Message: support.ScrubMessage(ex.Message, creds));
        }

        if (pollResult.Succeeded && scopedIds is null &&
            string.Equals(conn.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(dataset.DatasetKey.Trim(), "cases", StringComparison.OrdinalIgnoreCase))
        {
            var missed = new List<string>();
            pollResult = await AddOriginBackfillAsync(db, adapter, ctx, pollRequest, conn, pollResult, missed, ct);
            var completed = await CompletePollAsync(db, bus, conn, dataset, pollResult, creds, triggeredBy, now, ct, countedFailures);
            // After the poll is saved, so this save writes only the markers
            await ServiceNowCaseScope.MarkOriginRereadMissedAsync(db, conn.Id, missed, ct);
            return completed;
        }

        return await CompletePollAsync(db, bus, conn, dataset, pollResult, creds, triggeredBy, now, ct, countedFailures);
    }

    /// <summary>Most cases one poll re-reads for issue #468; the rest wait for the next poll.</summary>
    public const int OriginBackfillMax = 1000;

    /// <summary>
    /// Issue #468: also re-reads (GET only) cases still "Unknown" that were stored before contact_type was read
    /// (ServiceNowCaseScope.OriginUnreadSysIdsAsync), in batches, one rate-limit token each. Their old sys_updated_on
    /// never moves the watermark. A failed batch just ends the backfill: the poll itself has already succeeded.
    /// Issue #474: cases a successful batch asked for but did not return are added to <paramref name="missed"/>.
    /// </summary>
    private async Task<ConnectorPollResult> AddOriginBackfillAsync(
        SamSyncDbContext db, IConnectorAdapter adapter, ConnectorConnectionContext ctx, ConnectorPollRequest request,
        SharedPlatformConnection conn, ConnectorPollResult pollResult, List<string> missed, CancellationToken ct)
    {
        var have = pollResult.Records.Select(r => r.ExternalId).ToHashSet(StringComparer.Ordinal);
        var ids = (await ServiceNowCaseScope.OriginUnreadSysIdsAsync(db, conn.Id, ct))
            .Where(id => !have.Contains(id)).Take(OriginBackfillMax).ToList();
        if (ids.Count == 0) return pollResult;

        var fields = request.SelectedFields is { Count: > 0 } selected
            ? selected.Concat(["contact_type", "opened_by"]).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : request.SelectedFields;
        var records = pollResult.Records.ToList();
        foreach (var batch in ids.Chunk(ServiceNowCaseScope.BatchSize))
        {
            if (!await support.TryAcquireRateLimitAsync(db, conn, ct)) break;
            try
            {
                var result = await adapter.PollDatasetAsync(ctx, request with
                {
                    Watermark = null, SelectedFields = fields, FilterConfigJson = ServiceNowCaseScope.FilterFor(request.FilterConfigJson, batch)
                }, ct);
                if (!result.Succeeded) break;
                records.AddRange(result.Records);
                var returned = result.Records.Select(r => r.ExternalId).ToHashSet(StringComparer.Ordinal);
                missed.AddRange(batch.Where(id => !returned.Contains(id)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                support.Logger.LogWarning("Raised-via re-read stopped for connection {ConnectionId}: {Error}", conn.Id, ex.GetType().Name);
                break;
            }
        }

        return pollResult with { Records = records };
    }

    /// <summary>
    /// Reads the given sys_ids in batches, with no watermark: a record a case has only just started pointing at may not
    /// have changed in ServiceNow for years. Unchanged records cost nothing past the read (the upsert skips them).
    /// </summary>
    private static async Task<ConnectorPollResult> PollBySysIdsAsync(
        IConnectorAdapter adapter, ConnectorConnectionContext ctx, ConnectorPollRequest request, IReadOnlyList<string> sysIds, CancellationToken ct)
    {
        var records = new List<ConnectorPolledRecord>();
        var skippedEcho = 0;
        foreach (var batch in sysIds.Chunk(ServiceNowCaseScope.BatchSize))
        {
            var result = await adapter.PollDatasetAsync(
                ctx, request with { Watermark = null, FilterConfigJson = ServiceNowCaseScope.FilterFor(request.FilterConfigJson, batch) }, ct);
            if (!result.Succeeded) return result with { NextWatermark = request.Watermark };
            records.AddRange(result.Records);
            skippedEcho += result.SkippedEchoCount;
        }

        return new ConnectorPollResult(true, records, request.Watermark, 200, SkippedEchoCount: skippedEcho);
    }

    /// <summary>Saves a dataset read, whether the poller made it or a push-only job sent it in (see IngestPushedAsync).</summary>
    private async Task<DatasetPollResultDto> CompletePollAsync(
        SamSyncDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        SharedConnectionDataset dataset,
        ConnectorPollResult pollResult,
        ConnectorCredentials? creds,
        string? triggeredBy,
        DateTimeOffset now,
        CancellationToken ct,
        HashSet<Guid>? countedFailures = null)
    {
        var scrubbedMsg = support.ScrubMessage(pollResult.Message, creds);
        if (!pollResult.Succeeded)
        {
            await FailDatasetPollAsync(db, bus, conn, dataset, scrubbedMsg, pollResult.BlockedBySsrf, creds, now, ct, countedFailures);
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                Succeeded: false,
                Status: pollResult.BlockedBySsrf ? "Blocked" : "Failed",
                HttpStatusCode: pollResult.HttpStatusCode,
                PolledCount: 0, InsertedCount: 0, UpdatedCount: 0, UnchangedCount: 0,
                CanonicalProjectedCount: 0, UnmappedAccountCount: 0, SkippedEchoCount: pollResult.SkippedEchoCount,
                NextWatermark: dataset.LastWatermark,
                CircuitState: conn.CircuitState,
                BlockedBySsrf: pollResult.BlockedBySsrf,
                RateLimited: false,
                Message: scrubbedMsg,
                PolledAt: now);
        }

        var summary = await upsertPipeline.UpsertAndProjectAsync(
            db,
            conn,
            dataset,
            dataset.DatasetKey,
            pollResult.Records,
            ct);

        dataset.LastPolledAt = now;
        dataset.LastPollStatus = "Succeeded";
        dataset.LastRecordCount = pollResult.Records.Count;
        dataset.LastError = null;
        if (!string.IsNullOrWhiteSpace(pollResult.NextWatermark))
        {
            dataset.LastWatermark = pollResult.NextWatermark;
        }
        dataset.UpdatedAt = now;

        conn.LastTestedAt = now;
        conn.LastTestStatus = "Succeeded";
        conn.UpdatedAt = now;
        ConnectorSyncSupport.RecordSuccess(db, conn, now);

        await db.SaveChangesAsync(ct);

        support.Logger.LogInformation(
            "Polled {Platform}/{Dataset} for connection {ConnectionId} ({TriggeredBy}): {Count} polled ({Inserted} new, {Updated} updated, {Unchanged} unchanged).",
            OneLine(conn.PlatformType), OneLine(dataset.DatasetKey), conn.Id, OneLine(triggeredBy ?? "Manual"),
            pollResult.Records.Count, summary.InsertedCount, summary.UpdatedCount, summary.UnchangedCount);

        return new DatasetPollResultDto(
            DatasetId: dataset.Id,
            ConnectionId: conn.Id,
            PlatformType: conn.PlatformType,
            DatasetKey: dataset.DatasetKey,
            Succeeded: true,
            Status: "Succeeded",
            HttpStatusCode: pollResult.HttpStatusCode ?? 200,
            PolledCount: pollResult.Records.Count,
            InsertedCount: summary.InsertedCount,
            UpdatedCount: summary.UpdatedCount,
            UnchangedCount: summary.UnchangedCount,
            CanonicalProjectedCount: summary.CanonicalProjectedCount,
            UnmappedAccountCount: summary.UnmappedAccountCount,
            SkippedEchoCount: pollResult.SkippedEchoCount + summary.SkippedEchoCount,
            NextWatermark: dataset.LastWatermark,
            CircuitState: conn.CircuitState,
            BlockedBySsrf: false,
            RateLimited: false,
            Message: string.IsNullOrWhiteSpace(scrubbedMsg)
                ? $"Polled {pollResult.Records.Count} record(s)."
                : scrubbedMsg,
            PolledAt: now);
    }

    private async Task FailDatasetPollAsync(
        SamSyncDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        SharedConnectionDataset dataset,
        string scrubbedError,
        bool blockedBySsrf,
        ConnectorCredentials? creds,
        DateTimeOffset now,
        CancellationToken ct,
        HashSet<Guid>? countedFailures)
    {
        var finalMsg = support.ScrubMessage(scrubbedError, creds);
        var status = blockedBySsrf ? "Blocked" : "Failed";

        dataset.LastPolledAt = now;
        dataset.LastPollStatus = status;
        dataset.LastError = finalMsg;
        dataset.UpdatedAt = now;

        conn.UpdatedAt = now;
        // One failure per connection per run, however many of its data sets fail
        var opened = countedFailures?.Add(conn.Id) != false
            && await ConnectorSyncSupport.RecordFailureAsync(db, bus, conn, finalMsg, now, ct);

        await db.SaveChangesAsync(ct);

        if (opened)
        {
            support.WakeNotifyEngineFireAndForget();
        }
    }

    /// <summary>
    /// Issue #141: reads one ServiceNow case's "comments and work notes" for its AI summary, through the connection
    /// that synced the case. The text is returned, never stored. Null if ServiceNow couldn't be read.
    /// </summary>
    public async Task<string?> ReadServiceNowCaseNotesAsync(SamSyncDbContext db, string caseSysId, CancellationToken ct)
    {
        var connectionId = await db.ConnectorRecords.AsNoTracking()
            .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "cases" && r.ExternalId == caseSysId
                        && db.PlatformConnections.Any(c => c.Id == r.ConnectionId && c.ArchivedAt == null))
            .Select(r => (Guid?)r.ConnectionId)
            .FirstOrDefaultAsync(ct);
        var conn = connectionId is null ? null : await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == connectionId, ct);
        if (conn is null || support.AdapterRegistry.Resolve(conn.PlatformType) is not { } adapter) return null;

        using var scope = support.ScopeFactory.CreateScope();
        var creds = await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>().GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        // "case_notes" isn't a catalog dataset, so the adapter asks for exactly these fields.
        var result = await adapter.PollDatasetAsync(support.BuildContext(conn, creds), new ConnectorPollRequest(
            DatasetKey: "case_notes",
            SelectedFields: ["sys_id", "comments_and_work_notes"],
            FilterConfigJson: JsonSerializer.Serialize(new { table = "sn_customerservice_case", query = $"sys_id={caseSysId}" }),
            PageSize: 1,
            MaxPages: 1), ct);
        if (!result.Succeeded || result.Records.Count == 0) return null;

        using var doc = JsonDocument.Parse(result.Records[0].PayloadJson);
        // With display_value=all the journal text is only in display_value; value is empty.
        return doc.RootElement.TryGetProperty("comments_and_work_notes", out var f)
            ? f.ValueKind == JsonValueKind.Object && f.TryGetProperty("display_value", out var dv) ? dv.GetString() ?? "" : f.ToString()
            : "";
    }

    /// <summary>
    /// Issue #150: who wrote each comment and work note on these ServiceNow cases since a time, from sys_journal_field, through
    /// the connection that synced each case, and who those writers are (sys_user and their groups), so only our team's replies
    /// count. Read only. ReadCaseIds holds the cases whose journal and writers were read; IntegrationUsers the connections' own
    /// sign-in users, whose entries are syncs, not responses.
    /// </summary>
    public async Task<CaseJournal> ReadServiceNowJournalAsync(SamSyncDbContext db, IReadOnlyCollection<string> caseSysIds, DateTimeOffset since, CancellationToken ct)
    {
        var entries = new List<CaseJournalEntry>();
        var authors = new List<CaseJournalAuthor>();
        var read = new HashSet<string>(StringComparer.Ordinal);
        var integrationUsers = new List<string>();
        var byConnection = await db.ConnectorRecords.AsNoTracking()
            .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "cases" && caseSysIds.Contains(r.ExternalId))
            .Select(r => new { r.ConnectionId, r.ExternalId })
            .ToListAsync(ct);
        using var scope = support.ScopeFactory.CreateScope();
        var secrets = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        foreach (var group in byConnection.GroupBy(r => r.ConnectionId))
        {
            var conn = await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == group.Key && c.IsEnabled, ct);
            if (conn is null || support.AdapterRegistry.Resolve(conn.PlatformType) is not { } adapter) continue;
            var creds = await secrets.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
            if (!string.IsNullOrWhiteSpace(creds?.Username)) integrationUsers.Add(creds.Username.Trim());
            // Only real sys_ids (32 hex characters) go into the query, so a stored value can't change it
            var ids = group.Select(r => r.ExternalId).Distinct().Where(id => id.Length == 32 && id.All(char.IsAsciiHexDigit)).ToList();
            if (ids.Count == 0) continue;
            var context = support.BuildContext(conn, creds);
            Task<ConnectorPollResult> Poll(string table, string[] fields, string query) => adapter.PollDatasetAsync(context, new ConnectorPollRequest(
                DatasetKey: "case_journal",
                SelectedFields: fields,
                FilterConfigJson: JsonSerializer.Serialize(new { table, query = query + "^ORDERBYsys_created_on" }),
                PageSize: 1000,
                MaxPages: 20), ct);
            var result = await Poll("sys_journal_field", ["sys_id", "element_id", "sys_created_by", "sys_created_on"],
                $"element_idIN{string.Join(",", ids)}^elementINcomments,work_notes^sys_created_on>={since.UtcDateTime:yyyy-MM-dd HH:mm:ss}");
            if (!result.Succeeded) continue;
            var found = new List<CaseJournalEntry>();
            foreach (var record in result.Records)
            {
                using var doc = JsonDocument.Parse(record.PayloadJson);
                // sys_created_on's value is UTC, "yyyy-MM-dd HH:mm:ss"
                if (JournalField(doc, "element_id") is { } caseId && JournalField(doc, "sys_created_by") is { } by
                    && DateTime.TryParseExact(JournalField(doc, "sys_created_on"), "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var at))
                    found.Add(new CaseJournalEntry(caseId, by, new DateTimeOffset(at, TimeSpan.Zero)));
            }
            // Writers' names go into the query too, so only ones that can't break out of an IN list; any other writer stays unknown,
            // which counts as not our team
            var names = found.Select(e => e.CreatedBy.Trim()).Where(n => n.Length > 0 && !n.Any(ch => ch is ',' or '^' or '=' || char.IsControl(ch)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0)
            {
                var users = await Poll("sys_user", ["sys_id", "user_name", "email"], $"user_nameIN{string.Join(",", names)}");
                var members = await Poll("sys_user_grmember", ["sys_id", "user.user_name", "group"], $"user.user_nameIN{string.Join(",", names)}");
                // Without the writers a reply can't be placed, so the cases stay unread rather than guessed
                if (!users.Succeeded || !members.Succeeded) continue;
                var groups = members.Records.Select(r =>
                {
                    using var doc = JsonDocument.Parse(r.PayloadJson);
                    return (User: JournalField(doc, "user.user_name"), Group: JournalField(doc, "group", display: true));
                }).Where(m => m.User is not null && m.Group is not null).ToLookup(m => m.User!, m => m.Group!, StringComparer.OrdinalIgnoreCase);
                foreach (var record in users.Records)
                {
                    using var doc = JsonDocument.Parse(record.PayloadJson);
                    if (JournalField(doc, "user_name") is { } name)
                        authors.Add(new CaseJournalAuthor(name, JournalField(doc, "sys_id"), JournalField(doc, "email"), groups[name].ToList()));
                }
            }
            entries.AddRange(found);
            read.UnionWith(ids);
        }
        return new CaseJournal(entries, read, integrationUsers, authors);
    }

    // display_value=all returns {"value", "display_value"}; a reference's label (a group's name) is in display_value
    private static string? JournalField(JsonDocument doc, string name, bool display = false) => doc.RootElement.TryGetProperty(name, out var f)
        ? f.ValueKind == JsonValueKind.Object ? f.TryGetProperty(display ? "display_value" : "value", out var v) ? v.GetString() : null : f.GetString()
        : null;

    public static IReadOnlyList<string>? ParseSelectedFields(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = doc.RootElement.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Cast<string>()
                .ToList();
            return list.Count > 0 ? list : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
    // Log values can come from a job's request: keep each log entry on one line
    private static string OneLine(string? value) => (value ?? "").Replace("\r", " ").Replace("\n", " ");
}
