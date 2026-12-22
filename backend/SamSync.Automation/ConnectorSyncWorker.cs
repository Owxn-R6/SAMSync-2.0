using System.Collections.Concurrent;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

public sealed record ConnectorTestResponse(
    Guid ConnectionId,
    string PlatformType,
    string ConnectionName,
    string TestMode,
    bool Succeeded,
    string Status,
    int? HttpStatusCode,
    int LatencyMs,
    string Message,
    bool BlockedBySsrf,
    bool RateLimited,
    string CircuitState,
    int ConsecutiveFailures,
    DateTimeOffset TestedAt,
    IReadOnlyList<ConnectorTestStep>? Steps = null,
    ConnectorTestPreview? Preview = null);

public sealed record BulkTestResponse(
    int Total,
    int Succeeded,
    int Failed,
    int Blocked,
    DateTimeOffset TestedAt,
    IReadOnlyList<ConnectorTestResponse> Results);

public sealed record OAuthSignInResponse(Guid ConnectionId, bool Succeeded, int? HttpStatusCode, string Message);

public sealed record TestDraftConnectorRequest(
    Guid? ConnectionId,
    string PlatformType,
    string BaseUrl,
    string? AuthMode,
    string? TenantOrSiteKey,
    string? MetadataJson,
    string? TriggeredBy,
    ConnectorCredentials? Credentials);

public sealed record DatasetPollResultDto(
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
    DateTimeOffset PolledAt);

public sealed record ConnectionPollResponse(
    Guid ConnectionId,
    string ConnectionName,
    string PlatformType,
    bool Succeeded,
    string Status,
    string CircuitState,
    int TotalPolledRecords,
    int InsertedCount,
    int UpdatedCount,
    int UnchangedCount,
    int CanonicalProjectedCount,
    int UnmappedAccountCount,
    int SkippedEchoCount,
    IReadOnlyList<DatasetPollResultDto> Datasets,
    string Message,
    DateTimeOffset PolledAt);

/// <summary>
/// Records read by a separate scheduled job (today the Flexera case job, which needs a browser) and sent to the engine,
/// which saves them exactly as a poll would. ConnectionId may be left out when only one connection of the platform is enabled.
/// </summary>
public sealed record PushedRecordsRequest(
    string PlatformType,
    string DatasetKey,
    Guid? ConnectionId,
    bool Succeeded,
    string? Message,
    IReadOnlyList<PushedRecord>? Records,
    string? TriggeredBy = null);

public sealed record PushedRecord(string ExternalId, string PayloadJson, DateTimeOffset? SourceUpdatedAt);

public sealed record PushedRecordsResult(int StatusCode, string? Error, DatasetPollResultDto? Result);

public sealed record PollDueResponse(
    DateTimeOffset CheckedAt,
    int DueDatasetCount,
    int SucceededCount,
    int FailedCount,
    int BlockedCount,
    IReadOnlyList<DatasetPollResultDto> Results);

public sealed record OutboundJobResultDto(
    Guid JobId,
    Guid ConnectionId,
    string EntityTable,
    Guid EntityId,
    string Operation,
    string Status,
    string? ExternalId,
    string? ExternalNumber,
    int RetryCount,
    DateTimeOffset NextAttemptAt,
    string Message);

public sealed record OutboundProcessResponse(
    DateTimeOffset ProcessedAt,
    int ClaimedCount,
    int SucceededCount,
    int FailedCount,
    int DeadLetterCount,
    int DeferredCount,
    IReadOnlyList<OutboundJobResultDto> Jobs);

public sealed class ConnectorSyncWorker(
    IServiceScopeFactory scopeFactory,
    IConnectorAdapterRegistry adapterRegistry,
    ConnectorUpsertPipeline upsertPipeline,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<ConnectorSyncWorker> logger,
    TimeProvider? timeProvider = null,
    IJobLock? jobLock = null)
{
    public const int CircuitOpenFailureThreshold = 5;
    public const int MaxPushedRecords = 5000;
    public const int MaxPushedPayloadChars = 256 * 1024;

    /// <summary>Platforms whose data a separate job sends in (IngestPushedAsync); the poller never reads them.</summary>
    public static readonly IReadOnlySet<string> PushOnlyPlatforms =
        new HashSet<string>(["FlexeraCommunity", "FlexeraDocs"], StringComparer.OrdinalIgnoreCase);

    public static bool IsPushOnlyPlatform(string? platformType)
        => !string.IsNullOrWhiteSpace(platformType) && PushOnlyPlatforms.Contains(platformType.Trim());

    /// <summary>
    /// Saves records a push-only job read (see PushOnlyPlatforms) through the same pipeline and bookkeeping as a poll:
    /// staging in connector_records, projection, the dataset's last status, and the connection's failure count and circuit.
    /// A failed run (Succeeded false) is recorded as a failed poll, so the Connections tab shows it.
    /// </summary>
    public async Task<PushedRecordsResult> IngestPushedAsync(PushedRecordsRequest request, CancellationToken ct = default)
    {
        if (!IsPushOnlyPlatform(request.PlatformType))
        {
            return new PushedRecordsResult(400, "Only push-only platforms can send records in.", null);
        }
        if (string.IsNullOrWhiteSpace(request.DatasetKey))
        {
            return new PushedRecordsResult(400, "datasetKey is required.", null);
        }

        var records = request.Records ?? [];
        if (records.Count > MaxPushedRecords)
        {
            return new PushedRecordsResult(413, $"At most {MaxPushedRecords} records can be sent at once.", null);
        }
        if (records.Any(r => string.IsNullOrWhiteSpace(r.ExternalId) || r.ExternalId.Length > 256 ||
                             string.IsNullOrWhiteSpace(r.PayloadJson) || r.PayloadJson.Length > MaxPushedPayloadChars))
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

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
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

        var result = await CompletePollAsync(db, bus, conn, dataset, pollResult, null, request.TriggeredBy ?? "PushedJob", _time.GetUtcNow(), ct);
        return new PushedRecordsResult(200, null, result);
    }

    private static string? Truncate(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];
    private const int MaxTestAllParallelism = 4;
    private const int MaxOutboundBatchSize = 25;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<Guid, ConnectionRateLimiter> _rateLimiters = new();
    private readonly SemaphoreSlim _outboundClaimLock = new(1, 1);
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly IJobLock _jobLock = jobLock ?? new LocalJobLock();
    private readonly string? _notifyEngineUrl = configuration["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
    private readonly string? _internalKey = configuration["INTERNAL_SERVICE_KEY"]?.Trim();

    public async Task<ConnectorTestResponse?> TestConnectionAsync(
        Guid connectionId,
        string testMode = "Saved",
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        return await TestConnectionWithScopeAsync(scope.ServiceProvider, connectionId, testMode, triggeredBy, ct);
    }

    public async Task<ConnectorTestResponse> TestDraftAsync(
        TestDraftConnectorRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = _time.GetUtcNow();
        var platformType = request.PlatformType?.Trim() ?? string.Empty;
        var adapter = adapterRegistry.Resolve(platformType);
        if (adapter is null)
        {
            return new ConnectorTestResponse(
                ConnectionId: request.ConnectionId ?? Guid.Empty,
                PlatformType: platformType,
                ConnectionName: "Draft",
                TestMode: "Draft",
                Succeeded: false,
                Status: "Failed",
                HttpStatusCode: null,
                LatencyMs: 0,
                Message: $"Unsupported platformType '{platformType}'.",
                BlockedBySsrf: false,
                RateLimited: false,
                CircuitState: "Closed",
                ConsecutiveFailures: 0,
                TestedAt: now);
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<PlatformDbContext>();
        var secretStore = scope.ServiceProvider.GetService<IConnectorSecretStore>();

        ConnectorCredentials? creds = request.Credentials;
        Guid? logConnectionId = null;

        if (request.ConnectionId.HasValue && request.ConnectionId.Value != Guid.Empty && db is not null)
        {
            var existingConn = await db.PlatformConnections.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ConnectionId.Value && c.ArchivedAt == null, ct);

            if (existingConn is not null)
            {
                logConnectionId = existingConn.Id;
                if (creds is not null && string.IsNullOrWhiteSpace(creds.RefreshToken) && secretStore is not null &&
                    string.Equals(request.AuthMode?.Trim(), ConnectorAdapterBase.AuthorizationCodeAuthMode, StringComparison.OrdinalIgnoreCase))
                {
                    // The edit form never holds the refresh token, so a draft test of a signed-in connection reuses the stored one.
                    try
                    {
                        var stored = await secretStore.GetAsync(existingConn.Id, existingConn.KeyVaultSecretRef, ct);
                        if (!string.IsNullOrWhiteSpace(stored?.RefreshToken))
                        {
                            creds = creds with { RefreshToken = stored.RefreshToken };
                        }
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Could not load stored sign-in during draft test for {ConnectionId}.", existingConn.Id);
                    }
                }

                if (creds is null && secretStore is not null)
                {
                    try
                    {
                        creds = await secretStore.GetAsync(existingConn.Id, existingConn.KeyVaultSecretRef, ct);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Could not load stored credentials during draft test for {ConnectionId}.", existingConn.Id);
                    }
                }
            }
        }

        var ctx = new ConnectorConnectionContext(
            ConnectionId: logConnectionId ?? Guid.Empty,
            PlatformType: adapter.PlatformType,
            BaseUrl: request.BaseUrl?.Trim() ?? string.Empty,
            AuthMode: string.IsNullOrWhiteSpace(request.AuthMode) ? "OAuthClientCredentials" : request.AuthMode.Trim(),
            TenantOrSiteKey: string.IsNullOrWhiteSpace(request.TenantOrSiteKey) ? null : request.TenantOrSiteKey.Trim(),
            Credentials: creds,
            MetadataJson: string.IsNullOrWhiteSpace(request.MetadataJson) ? "{}" : request.MetadataJson);

        ConnectorTestResult result;
        try
        {
            result = await adapter.TestConnectionAsync(ctx, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result = new ConnectorTestResult(false, null, 0, ScrubMessage(ex.Message, creds));
        }

        var scrubbedMsg = ScrubMessage(result.Message, creds);
        var status = result.Succeeded ? "Succeeded" : (result.BlockedBySsrf ? "Blocked" : "Failed");

        if (db is not null && logConnectionId.HasValue)
        {
            db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
            {
                Id = Guid.NewGuid(),
                ConnectionId = logConnectionId.Value,
                PlatformType = adapter.PlatformType,
                TestMode = "Draft",
                Status = status,
                HttpStatusCode = result.HttpStatusCode,
                LatencyMs = Math.Max(0, result.LatencyMs),
                Message = scrubbedMsg,
                TriggeredBy = string.IsNullOrWhiteSpace(request.TriggeredBy) ? null : request.TriggeredBy.Trim(),
                TestedAt = now
            });
            await db.SaveChangesAsync(ct);
        }

        return new ConnectorTestResponse(
            ConnectionId: logConnectionId ?? Guid.Empty,
            PlatformType: adapter.PlatformType,
            ConnectionName: "Draft",
            TestMode: "Draft",
            Succeeded: result.Succeeded,
            Status: status,
            HttpStatusCode: result.HttpStatusCode,
            LatencyMs: Math.Max(0, result.LatencyMs),
            Message: scrubbedMsg,
            BlockedBySsrf: result.BlockedBySsrf,
            RateLimited: false,
            CircuitState: "Closed",
            ConsecutiveFailures: 0,
            TestedAt: now,
            Steps: ScrubSteps(result.Steps, creds),
            Preview: ScrubPreview(result.Preview, creds));
    }

    public async Task<BulkTestResponse> TestAllAsync(
        string? triggeredBy = null,
        bool includeDisabled = false,
        string? platformType = null,
        CancellationToken ct = default)
    {
        List<Guid> connectionIds;
        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var query = db.PlatformConnections.AsNoTracking()
                .Where(c => c.ArchivedAt == null);

            if (!includeDisabled)
            {
                query = query.Where(c => c.IsEnabled);
            }

            if (!string.IsNullOrWhiteSpace(platformType))
            {
                var filterPlatform = platformType.Trim();
                query = query.Where(c => c.PlatformType == filterPlatform);
            }

            connectionIds = await query
                .OrderBy(c => c.PlatformType)
                .ThenBy(c => c.ConnectionName)
                .Select(c => c.Id)
                .ToListAsync(ct);
        }

        var results = new ConcurrentBag<ConnectorTestResponse>();
        using var gate = new SemaphoreSlim(MaxTestAllParallelism, MaxTestAllParallelism);

        var tasks = connectionIds.Select(async id =>
        {
            await gate.WaitAsync(ct);
            try
            {
                using var taskScope = scopeFactory.CreateScope();
                var res = await TestConnectionWithScopeAsync(taskScope.ServiceProvider, id, "ForceAll", triggeredBy, ct);
                if (res is not null)
                {
                    results.Add(res);
                }
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);

        var ordered = results
            .OrderBy(r => r.PlatformType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ConnectionName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BulkTestResponse(
            Total: ordered.Count,
            Succeeded: ordered.Count(r => r.Status == "Succeeded"),
            Failed: ordered.Count(r => r.Status == "Failed"),
            Blocked: ordered.Count(r => r.Status == "Blocked"),
            TestedAt: _time.GetUtcNow(),
            Results: ordered);
    }

    public async Task<ConnectionPollResponse?> PollConnectionAsync(
        Guid connectionId,
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        var conn = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId && c.ArchivedAt == null, ct);
        if (conn is null)
        {
            return null;
        }

        var now = _time.GetUtcNow();
        if (!conn.IsEnabled)
        {
            return new ConnectionPollResponse(
                conn.Id, conn.ConnectionName, conn.PlatformType, false, "Blocked", conn.CircuitState,
                0, 0, 0, 0, 0, 0, 0, [], "Connection is disabled.", now);
        }

        if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
        {
            return new ConnectionPollResponse(
                conn.Id, conn.ConnectionName, conn.PlatformType, false, "Blocked", conn.CircuitState,
                0, 0, 0, 0, 0, 0, 0, [], "Connection circuit is Open; run Force Test to verify recovery.", now);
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
        foreach (var ds in datasets)
        {
            if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
            {
                datasetResults.Add(new DatasetPollResultDto(
                    ds.Id, conn.Id, conn.PlatformType, ds.DatasetKey,
                    false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, ds.LastWatermark,
                    conn.CircuitState, false, false, "Skipped: connection circuit opened during poll.", _time.GetUtcNow()));
                continue;
            }

            var res = await PollDatasetInternalAsync(db, secretStore, bus, conn, ds, triggeredBy, ct);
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
            PolledAt: _time.GetUtcNow());
    }

    public async Task<DatasetPollResultDto?> PollDatasetAsync(
        Guid datasetId,
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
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
                conn.CircuitState, false, false, "Connection or dataset is disabled.", _time.GetUtcNow());
        }

        if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
        {
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, "Connection circuit is Open; run Force Test to verify recovery.", _time.GetUtcNow());
        }

        return await PollDatasetInternalAsync(db, secretStore, bus, conn, dataset, triggeredBy, ct);
    }

    public async Task<PollDueResponse> PollDueAsync(
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        // A run that outlasts the poller job's curl carries on, and the retry finds it still busy: one run at a time, so no
        // dataset is read twice at once.
        await using var turn = await _jobLock.AcquireAsync("automation:poll-due", wait: false, ct);
        if (turn is null)
        {
            return new PollDueResponse(_time.GetUtcNow(), 0, 0, 0, 0, []);
        }

        return await PollDueLockedAsync(triggeredBy, ct);
    }

    private async Task<PollDueResponse> PollDueLockedAsync(string? triggeredBy, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        var now = _time.GetUtcNow();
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

        foreach (var ds in datasets)
        {
            if (!connMap.TryGetValue(ds.ConnectionId, out var conn)) continue;
            if (IsPushOnlyPlatform(conn.PlatformType)) continue;

            var intervalMinutes = Math.Clamp(ds.PollingIntervalMinutes, 1, 43_200);
            var isDue = !ds.LastPolledAt.HasValue || ds.LastPolledAt.Value.AddMinutes(intervalMinutes) <= now;
            if (!isDue) continue;

            if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new DatasetPollResultDto(
                    ds.Id, conn.Id, conn.PlatformType, ds.DatasetKey,
                    false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, ds.LastWatermark,
                    conn.CircuitState, false, false, "Skipped: connection circuit breaker is Open.", _time.GetUtcNow()));
                continue;
            }

            var res = await PollDatasetInternalAsync(db, secretStore, bus, conn, ds, triggeredBy ?? "ScheduledPoller", ct);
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

    public async Task<OutboundProcessResponse> ProcessOutboundAsync(
        int batchSize = MaxOutboundBatchSize,
        CancellationToken ct = default)
    {
        var clampedBatch = Math.Clamp(batchSize, 1, MaxOutboundBatchSize);
        var now = _time.GetUtcNow();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        List<PlatformOutboundSyncJob> claimedJobs;
        await _outboundClaimLock.WaitAsync(ct);
        try
        {
            claimedJobs = await ClaimDueOutboundJobsAsync(db, clampedBatch, now, ct);
        }
        finally
        {
            _outboundClaimLock.Release();
        }

        var results = new List<OutboundJobResultDto>(claimedJobs.Count);
        var succeededCount = 0;
        var failedCount = 0;
        var deadLetterCount = 0;
        var deferredCount = 0;

        foreach (var job in claimedJobs)
        {
            var processTime = _time.GetUtcNow();
            var conn = await db.PlatformConnections
                .FirstOrDefaultAsync(c => c.Id == job.ConnectionId && c.ArchivedAt == null, ct);

            if (conn is null || !conn.IsEnabled)
            {
                var err = conn is null
                    ? "Target platform connection was not found."
                    : "Target platform connection is disabled.";
                ApplyOutboundFailure(job, err, creds: null, processTime);
                await db.SaveChangesAsync(ct);

                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;

                results.Add(ToJobDto(job, null, err));
                continue;
            }

            if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
            {
                var deferMsg = "Deferred: target connection circuit breaker is Open.";
                job.Status = "Failed";
                job.LastError = deferMsg;
                job.NextAttemptAt = processTime.AddMinutes(5);
                await db.SaveChangesAsync(ct);
                deferredCount++;
                results.Add(ToJobDto(job, null, deferMsg));
                continue;
            }

            if (!TryAcquireRateLimit(conn))
            {
                var rateMsg = $"Rate limit exceeded ({Math.Clamp(conn.RateLimitRpm, 1, 6000)} RPM); deferred.";
                job.Status = "Failed";
                job.LastError = rateMsg;
                job.NextAttemptAt = processTime.AddSeconds(30);
                await db.SaveChangesAsync(ct);
                deferredCount++;
                results.Add(ToJobDto(job, null, rateMsg));
                continue;
            }

            var adapter = adapterRegistry.Resolve(conn.PlatformType);
            if (adapter is null)
            {
                var err = $"No connector adapter registered for platform '{conn.PlatformType}'.";
                ApplyOutboundFailure(job, err, creds: null, processTime);
                await db.SaveChangesAsync(ct);
                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;
                results.Add(ToJobDto(job, null, err));
                continue;
            }

            ConnectorCredentials? creds = null;
            try
            {
                creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var err = ScrubMessage($"Failed to retrieve connector credentials: {ex.Message}", null);
                ApplyOutboundFailure(job, err, null, processTime);
                var openedCircuit = await RecordFailureAsync(db, bus, conn, err, processTime, ct);
                await db.SaveChangesAsync(ct);
                if (openedCircuit)
                {
                    WakeNotifyEngineFireAndForget();
                }
                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;
                results.Add(ToJobDto(job, null, err));
                continue;
            }

            var effectiveOperation = job.Operation;
            var effectiveExternalId = job.ExternalId;
            if (string.Equals(job.EntityTable, "shared.cases", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(job.EntityTable, "cases", StringComparison.OrdinalIgnoreCase))
            {
                var caseRow = await db.Cases.AsNoTracking()
                    .Where(c => c.Id == job.EntityId)
                    .Select(c => new { c.ServicenowCaseId })
                    .FirstOrDefaultAsync(ct);

                if (!string.IsNullOrWhiteSpace(caseRow?.ServicenowCaseId))
                {
                    effectiveOperation = "Update";
                    effectiveExternalId = caseRow.ServicenowCaseId.Trim();
                    if (string.IsNullOrWhiteSpace(job.ExternalId))
                    {
                        job.ExternalId = effectiveExternalId;
                    }
                }
            }

            var ctx = BuildContext(conn, creds);
            var req = new ConnectorOutboundRequest(
                JobId: job.Id,
                EntityTable: job.EntityTable,
                EntityId: job.EntityId,
                Operation: effectiveOperation,
                ExternalId: effectiveExternalId,
                PayloadJson: job.PayloadJson,
                DatasetKey: ResolveOutboundDatasetKey(job.EntityTable));

            ConnectorOutboundResult outboundResult;
            try
            {
                outboundResult = await adapter.PushOutboundAsync(ctx, req, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                outboundResult = new ConnectorOutboundResult(
                    Succeeded: false,
                    ExternalId: job.ExternalId,
                    ExternalNumber: null,
                    HttpStatusCode: null,
                    ResponseJson: null,
                    Message: ScrubMessage(ex.Message, creds));
            }

            var scrubbedMsg = ScrubMessage(outboundResult.Message, creds);

            // Not a failure: it mustn't count towards the circuit breaker, which would stop the inbound sync too
            if (outboundResult.SendingDisabled)
            {
                job.Status = "NotSent";
                job.LastError = null;
                await db.SaveChangesAsync(ct);
                results.Add(ToJobDto(job, null, scrubbedMsg));
                continue;
            }

            if (outboundResult.Succeeded)
            {
                job.Status = "Succeeded";
                job.ProcessedAt = processTime;
                job.LastError = null;
                job.ResponseJson = outboundResult.ResponseJson;
                if (!string.IsNullOrWhiteSpace(outboundResult.ExternalId))
                {
                    job.ExternalId = outboundResult.ExternalId.Trim();
                }

                await WriteBackCanonicalOutboundAsync(db, conn, job, outboundResult, processTime, ct);
                RecordSuccess(db, conn, processTime);
                await db.SaveChangesAsync(ct);

                succeededCount++;
                results.Add(ToJobDto(job, outboundResult.ExternalNumber, scrubbedMsg));
            }
            else
            {
                ApplyOutboundFailure(job, scrubbedMsg, creds, processTime);
                var openedCircuit = await RecordFailureAsync(db, bus, conn, scrubbedMsg, processTime, ct);
                await db.SaveChangesAsync(ct);

                if (openedCircuit)
                {
                    WakeNotifyEngineFireAndForget();
                }

                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;

                results.Add(ToJobDto(job, null, scrubbedMsg));
            }
        }

        return new OutboundProcessResponse(
            ProcessedAt: _time.GetUtcNow(),
            ClaimedCount: claimedJobs.Count,
            SucceededCount: succeededCount,
            FailedCount: failedCount,
            DeadLetterCount: deadLetterCount,
            DeferredCount: deferredCount,
            Jobs: results);
    }

    private async Task<ConnectorTestResponse?> TestConnectionWithScopeAsync(
        IServiceProvider scopedServices,
        Guid connectionId,
        string testMode,
        string? triggeredBy,
        CancellationToken ct)
    {
        var db = scopedServices.GetRequiredService<PlatformDbContext>();
        var secretStore = scopedServices.GetRequiredService<IConnectorSecretStore>();
        var bus = scopedServices.GetService<IMessageBus>();

        var conn = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId && c.ArchivedAt == null, ct);
        if (conn is null)
        {
            return null;
        }

        var now = _time.GetUtcNow();

        if (!TryAcquireRateLimit(conn))
        {
            var msg = $"Local rate limit exceeded ({Math.Clamp(conn.RateLimitRpm, 1, 6000)} RPM).";
            db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
            {
                Id = Guid.NewGuid(),
                ConnectionId = conn.Id,
                PlatformType = conn.PlatformType,
                TestMode = testMode,
                Status = "Blocked",
                HttpStatusCode = 429,
                LatencyMs = 0,
                Message = msg,
                TriggeredBy = triggeredBy,
                TestedAt = now
            });
            await db.SaveChangesAsync(ct);

            return new ConnectorTestResponse(
                conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
                Succeeded: false, Status: "Blocked", HttpStatusCode: 429, LatencyMs: 0,
                Message: msg, BlockedBySsrf: false, RateLimited: true,
                CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now);
        }

        var adapter = adapterRegistry.Resolve(conn.PlatformType);
        if (adapter is null)
        {
            var msg = $"No connector adapter registered for platform '{conn.PlatformType}'.";
            return await FinalizeTestFailureAsync(db, bus, conn, testMode, triggeredBy, null, 0, msg, blockedBySsrf: false, creds: null, now, ct);
        }

        ConnectorCredentials? creds = null;
        try
        {
            creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var msg = ScrubMessage($"Failed to load connector credentials: {ex.Message}", null);
            return await FinalizeTestFailureAsync(db, bus, conn, testMode, triggeredBy, null, 0, msg, blockedBySsrf: false, creds: null, now, ct);
        }

        var ctx = BuildContext(conn, creds);
        ConnectorTestResult result;
        try
        {
            result = await adapter.TestConnectionAsync(ctx, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result = new ConnectorTestResult(false, null, 0, ScrubMessage(ex.Message, creds));
        }

        var scrubbedMsg = ScrubMessage(result.Message, creds);
        if (result.Succeeded)
        {
            conn.LastTestedAt = now;
            conn.LastTestStatus = "Succeeded";
            conn.UpdatedAt = now;
            RecordSuccess(db, conn, now);

            db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
            {
                Id = Guid.NewGuid(),
                ConnectionId = conn.Id,
                PlatformType = conn.PlatformType,
                TestMode = testMode,
                Status = "Succeeded",
                HttpStatusCode = result.HttpStatusCode,
                LatencyMs = Math.Max(0, result.LatencyMs),
                Message = scrubbedMsg,
                TriggeredBy = triggeredBy,
                TestedAt = now
            });

            await db.SaveChangesAsync(ct);

            return new ConnectorTestResponse(
                conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
                Succeeded: true, Status: "Succeeded", HttpStatusCode: result.HttpStatusCode,
                LatencyMs: Math.Max(0, result.LatencyMs), Message: scrubbedMsg,
                BlockedBySsrf: false, RateLimited: false,
                CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now,
                Steps: ScrubSteps(result.Steps, creds),
                Preview: ScrubPreview(result.Preview, creds));
        }

        var failed = await FinalizeTestFailureAsync(
            db, bus, conn, testMode, triggeredBy,
            result.HttpStatusCode, result.LatencyMs, scrubbedMsg,
            result.BlockedBySsrf, creds, now, ct);
        return failed with { Steps = ScrubSteps(result.Steps, creds) };
    }

    private async Task<ConnectorTestResponse> FinalizeTestFailureAsync(
        PlatformDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        string testMode,
        string? triggeredBy,
        int? httpStatusCode,
        int latencyMs,
        string scrubbedMessage,
        bool blockedBySsrf,
        ConnectorCredentials? creds,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var finalMsg = ScrubMessage(scrubbedMessage, creds);
        var status = blockedBySsrf ? "Blocked" : "Failed";

        conn.LastTestedAt = now;
        conn.LastTestStatus = status;
        conn.UpdatedAt = now;

        var openedCircuit = await RecordFailureAsync(db, bus, conn, finalMsg, now, ct);

        db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
        {
            Id = Guid.NewGuid(),
            ConnectionId = conn.Id,
            PlatformType = conn.PlatformType,
            TestMode = testMode,
            Status = status,
            HttpStatusCode = httpStatusCode,
            LatencyMs = Math.Max(0, latencyMs),
            Message = finalMsg,
            TriggeredBy = triggeredBy,
            TestedAt = now
        });

        await db.SaveChangesAsync(ct);

        if (openedCircuit)
        {
            WakeNotifyEngineFireAndForget();
        }

        return new ConnectorTestResponse(
            conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
            Succeeded: false, Status: status, HttpStatusCode: httpStatusCode,
            LatencyMs: Math.Max(0, latencyMs), Message: finalMsg,
            BlockedBySsrf: blockedBySsrf, RateLimited: false,
            CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now);
    }

    /// <summary>A step-by-step test's steps, with any credential scrubbed out of their text (the adapters never put one there, but this makes sure).</summary>
    // Same scrub as messages, on every piece of text in a preview, in case a platform echoes a key back in a name
    private ConnectorTestPreview? ScrubPreview(ConnectorTestPreview? preview, ConnectorCredentials? creds)
        => preview is null ? null : new ConnectorTestPreview(
            preview.Figures.Select(f => new ConnectorPreviewFigure(ScrubMessage(f.Label, creds), ScrubMessage(f.Value, creds))).ToList(),
            preview.Tables.Select(t => new ConnectorPreviewTable(
                ScrubMessage(t.Title, creds),
                t.Columns.Select(c => ScrubMessage(c, creds)).ToList(),
                t.Rows.Select(r => (IReadOnlyList<string>)r.Select(c => ScrubMessage(c, creds)).ToList()).ToList())).ToList(),
            preview.Problems.Select(p => ScrubMessage(p, creds)).ToList());

    private IReadOnlyList<ConnectorTestStep>? ScrubSteps(IReadOnlyList<ConnectorTestStep>? steps, ConnectorCredentials? creds)
        => steps?.Select(s => s with { Text = ScrubMessage(s.Text, creds) }).ToList();

    private async Task<DatasetPollResultDto> PollDatasetInternalAsync(
        PlatformDbContext db,
        IConnectorSecretStore secretStore,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        SharedConnectionDataset dataset,
        string? triggeredBy,
        CancellationToken ct)
    {
        var now = _time.GetUtcNow();

        if (IsPushOnlyPlatform(conn.PlatformType))
        {
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Blocked", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false,
                $"{conn.PlatformType} data is sent in by its own scheduled job, not read by the poller.", now);
        }

        if (!TryAcquireRateLimit(conn))
        {
            var rateMsg = $"Local rate limit exceeded ({Math.Clamp(conn.RateLimitRpm, 1, 6000)} RPM).";
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                Succeeded: false, Status: "Blocked", HttpStatusCode: 429,
                0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, BlockedBySsrf: false, RateLimited: true,
                Message: rateMsg, PolledAt: now);
        }

        var adapter = adapterRegistry.Resolve(conn.PlatformType);
        if (adapter is null)
        {
            var err = $"No connector adapter registered for platform '{conn.PlatformType}'.";
            await FailDatasetPollAsync(db, bus, conn, dataset, err, blockedBySsrf: false, creds: null, now, ct);
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Failed", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, err, now);
        }

        ConnectorCredentials? creds = null;
        try
        {
            creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var err = ScrubMessage($"Failed to load connector credentials: {ex.Message}", null);
            await FailDatasetPollAsync(db, bus, conn, dataset, err, blockedBySsrf: false, creds: null, now, ct);
            return new DatasetPollResultDto(
                dataset.Id, conn.Id, conn.PlatformType, dataset.DatasetKey,
                false, "Failed", null, 0, 0, 0, 0, 0, 0, 0, dataset.LastWatermark,
                conn.CircuitState, false, false, err, now);
        }

        var ctx = BuildContext(conn, creds);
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
                Message: ScrubMessage(ex.Message, creds));
        }

        return await CompletePollAsync(db, bus, conn, dataset, pollResult, creds, triggeredBy, now, ct);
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
        PlatformDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        SharedConnectionDataset dataset,
        ConnectorPollResult pollResult,
        ConnectorCredentials? creds,
        string? triggeredBy,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var scrubbedMsg = ScrubMessage(pollResult.Message, creds);
        if (!pollResult.Succeeded)
        {
            await FailDatasetPollAsync(db, bus, conn, dataset, scrubbedMsg, pollResult.BlockedBySsrf, creds, now, ct);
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
        RecordSuccess(db, conn, now);

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Polled {Platform}/{Dataset} for connection {ConnectionId} ({TriggeredBy}): {Count} polled ({Inserted} new, {Updated} updated, {Unchanged} unchanged).",
            conn.PlatformType, dataset.DatasetKey, conn.Id, triggeredBy ?? "Manual",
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
        PlatformDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        SharedConnectionDataset dataset,
        string scrubbedError,
        bool blockedBySsrf,
        ConnectorCredentials? creds,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var finalMsg = ScrubMessage(scrubbedError, creds);
        var status = blockedBySsrf ? "Blocked" : "Failed";

        dataset.LastPolledAt = now;
        dataset.LastPollStatus = status;
        dataset.LastError = finalMsg;
        dataset.UpdatedAt = now;

        conn.UpdatedAt = now;
        var opened = await RecordFailureAsync(db, bus, conn, finalMsg, now, ct);

        await db.SaveChangesAsync(ct);

        if (opened)
        {
            WakeNotifyEngineFireAndForget();
        }
    }

    private static async Task<List<PlatformOutboundSyncJob>> ClaimDueOutboundJobsAsync(
        PlatformDbContext db,
        int batchSize,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var conn = db.Database.GetDbConnection();
                if (conn.State != ConnectionState.Open)
                {
                    await conn.OpenAsync(ct);
                }

                var claimedIds = new List<Guid>(batchSize);
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx.GetDbTransaction();
                    cmd.CommandText = """
                        UPDATE platform.outbound_sync_jobs
                        SET status = 'Processing'
                        WHERE id IN (
                            SELECT id
                            FROM platform.outbound_sync_jobs
                            WHERE status IN ('Pending', 'Failed')
                              AND next_attempt_at <= @now
                            ORDER BY next_attempt_at ASC, created_at ASC
                            LIMIT @batchSize
                            FOR UPDATE SKIP LOCKED
                        )
                        RETURNING id;
                        """;

                    var pNow = cmd.CreateParameter();
                    pNow.ParameterName = "@now";
                    pNow.Value = now;
                    cmd.Parameters.Add(pNow);

                    var pBatch = cmd.CreateParameter();
                    pBatch.ParameterName = "@batchSize";
                    pBatch.Value = batchSize;
                    cmd.Parameters.Add(pBatch);

                    await using var reader = await cmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        claimedIds.Add(reader.GetGuid(0));
                    }
                }

                if (claimedIds.Count == 0)
                {
                    await tx.CommitAsync(ct);
                    return [];
                }

                var jobs = await db.OutboundSyncJobs
                    .Where(j => claimedIds.Contains(j.Id))
                    .OrderBy(j => j.NextAttemptAt)
                    .ThenBy(j => j.CreatedAt)
                    .ToListAsync(ct);

                await tx.CommitAsync(ct);
                return jobs;
            });
        }

        // InMemory EF Core fallback (synchronized via _outboundClaimLock)
        var dueJobs = await db.OutboundSyncJobs
            .Where(j => (j.Status == "Pending" || j.Status == "Failed") && j.NextAttemptAt <= now)
            .OrderBy(j => j.NextAttemptAt)
            .ThenBy(j => j.CreatedAt)
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var job in dueJobs)
        {
            job.Status = "Processing";
        }

        if (dueJobs.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return dueJobs;
    }

    private static async Task WriteBackCanonicalOutboundAsync(
        PlatformDbContext db,
        SharedPlatformConnection conn,
        PlatformOutboundSyncJob job,
        ConnectorOutboundResult result,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (!string.Equals(conn.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!string.Equals(job.EntityTable, "shared.cases", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(job.EntityTable, "cases", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var caseEntity = await db.Cases.FirstOrDefaultAsync(c => c.Id == job.EntityId, ct);
        if (caseEntity is null)
        {
            return;
        }

        var changed = false;
        if (!string.IsNullOrWhiteSpace(result.ExternalId) &&
            (string.Equals(job.Operation, "Create", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(caseEntity.ServicenowCaseId)))
        {
            caseEntity.ServicenowCaseId = result.ExternalId.Trim();
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(result.ExternalNumber) &&
            string.IsNullOrWhiteSpace(caseEntity.CaseNumber))
        {
            caseEntity.CaseNumber = result.ExternalNumber.Trim();
            changed = true;
        }

        if (changed)
        {
            caseEntity.UpdatedAt = now;
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = null,
                SourceApp = "automation",
                Action = "CaseOutboundSynced",
                EntitySchema = "shared",
                EntityTable = "cases",
                EntityId = caseEntity.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    jobId = job.Id,
                    connectionId = conn.Id,
                    servicenowCaseId = caseEntity.ServicenowCaseId,
                    caseNumber = caseEntity.CaseNumber
                }, JsonOptions),
                OccurredAt = now
            });
        }
    }

    private void ApplyOutboundFailure(
        PlatformOutboundSyncJob job,
        string errorMessage,
        ConnectorCredentials? creds,
        DateTimeOffset now)
    {
        var scrubbed = ScrubMessage(errorMessage, creds);
        job.RetryCount += 1;
        job.LastError = string.IsNullOrWhiteSpace(scrubbed) ? "Outbound push failed." : scrubbed;

        var effectiveMax = job.MaxRetries > 0 ? job.MaxRetries : 5;
        if (job.RetryCount >= effectiveMax)
        {
            job.Status = "DeadLetter";
            job.ProcessedAt = now;
        }
        else
        {
            job.Status = "Failed";
            var backoffSeconds = Math.Min(3600, (int)Math.Pow(2, job.RetryCount) * 15);
            job.NextAttemptAt = now.AddSeconds(backoffSeconds);
        }
    }

    private static void RecordSuccess(
        PlatformDbContext db,
        SharedPlatformConnection conn,
        DateTimeOffset now)
    {
        var wasNotClosed = !string.Equals(conn.CircuitState, "Closed", StringComparison.OrdinalIgnoreCase);

        conn.ConsecutiveFailures = 0;
        conn.CircuitState = "Closed";
        conn.CircuitOpenedAt = null;
        conn.LastError = null;
        conn.UpdatedAt = now;

        if (wasNotClosed)
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = null,
                SourceApp = "automation",
                Action = "PlatformConnectionCircuitClosed",
                EntitySchema = "shared",
                EntityTable = "platform_connections",
                EntityId = conn.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    conn.PlatformType,
                    connectionName = conn.ConnectionName,
                    circuitState = "Closed"
                }, JsonOptions),
                OccurredAt = now
            });
        }
    }

    private async Task<bool> RecordFailureAsync(
        PlatformDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        string scrubbedError,
        DateTimeOffset now,
        CancellationToken ct)
    {
        conn.ConsecutiveFailures += 1;
        conn.LastError = scrubbedError;
        conn.UpdatedAt = now;

        if (conn.ConsecutiveFailures >= CircuitOpenFailureThreshold &&
            !string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
        {
            conn.CircuitState = "Open";
            conn.CircuitOpenedAt = now;

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = null,
                SourceApp = "automation",
                Action = "PlatformConnectionCircuitOpened",
                EntitySchema = "shared",
                EntityTable = "platform_connections",
                EntityId = conn.Id,
                DiffJson = SecretScrubber.Scrub(JsonSerializer.Serialize(new
                {
                    conn.PlatformType,
                    connectionName = conn.ConnectionName,
                    consecutiveFailures = conn.ConsecutiveFailures,
                    circuitState = "Open",
                    lastError = scrubbedError
                }, JsonOptions)),
                OccurredAt = now
            });

            if (bus is not null)
            {
                await bus.PublishAsync(
                    "automation",
                    "automation.connector.circuit_opened",
                    new
                    {
                        connectionId = conn.Id,
                        connectionName = conn.ConnectionName,
                        platformType = conn.PlatformType,
                        consecutiveFailures = conn.ConsecutiveFailures,
                        lastError = scrubbedError,
                        recipientRoles = new[] { "Admin" },
                        title = $"Connector Circuit Opened: {conn.ConnectionName}",
                        message = $"{conn.PlatformType} connection '{conn.ConnectionName}' failed {conn.ConsecutiveFailures} consecutive times and was tripped to Open.",
                        deepLinkUrl = "/connections"
                    },
                    correlationId: conn.Id.ToString("N"),
                    ct: ct);
            }

            return true;
        }

        return false;
    }

    private bool TryAcquireRateLimit(SharedPlatformConnection conn)
    {
        var rpm = Math.Clamp(conn.RateLimitRpm <= 0 ? 60 : conn.RateLimitRpm, 1, 6000);
        var limiter = _rateLimiters.GetOrAdd(conn.Id, _ => new ConnectionRateLimiter(_time));
        return limiter.TryAcquire(rpm);
    }

    private string ScrubMessage(string? message, ConnectorCredentials? creds)
    {
        var secrets = new List<string?>(5 + (creds?.CustomHeaders?.Count ?? 0))
        {
            creds?.ClientSecret,
            creds?.ApiKey,
            creds?.Password,
            creds?.BearerToken,
            creds?.RefreshToken,
            _internalKey
        };

        if (creds?.CustomHeaders is { Count: > 0 })
        {
            foreach (var headerValue in creds.CustomHeaders.Values)
            {
                secrets.Add(headerValue);
            }
        }

        var scrubbed = SecretScrubber.Scrub(message, [.. secrets]);
        return scrubbed.Length <= 2000 ? scrubbed : scrubbed[..2000] + "...";
    }

    /// <summary>
    /// Finishes an OAuth authorization-code sign-in for a saved connection: swaps the code for tokens and stores
    /// only the refresh token, encrypted with the rest of the connection's credentials.
    /// </summary>
    public async Task<OAuthSignInResponse?> ExchangeOAuthCodeAsync(
        Guid connectionId,
        string code,
        string redirectUri,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<PlatformDbContext>();
        var secretStore = scope.ServiceProvider.GetService<IConnectorSecretStore>();
        if (db is null || secretStore is null)
        {
            return new OAuthSignInResponse(connectionId, false, null, "The credential store is not configured.");
        }

        var conn = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == connectionId && c.ArchivedAt == null, ct);
        if (conn is null) return null;

        if (!string.Equals(conn.AuthMode?.Trim(), ConnectorAdapterBase.AuthorizationCodeAuthMode, StringComparison.OrdinalIgnoreCase))
        {
            return new OAuthSignInResponse(conn.Id, false, null, "Set the connection's auth mode to OAuthAuthorizationCode before signing in.");
        }

        if (adapterRegistry.Resolve(conn.PlatformType) is not IOAuthAuthorizationCodeAdapter oauthAdapter)
        {
            return new OAuthSignInResponse(conn.Id, false, null, $"Sign-in is not supported for platform '{conn.PlatformType}'.");
        }

        var creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        var ctx = BuildContext(conn, creds);
        OAuthCodeExchangeResult result;
        try
        {
            result = await oauthAdapter.ExchangeAuthorizationCodeAsync(ctx, code, redirectUri, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new OAuthSignInResponse(conn.Id, false, null, ScrubMessage($"Sign-in failed: {ex.Message}", creds));
        }

        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.RefreshToken) || creds is null)
        {
            return new OAuthSignInResponse(conn.Id, false, result.HttpStatusCode, ScrubMessage(result.Message, creds));
        }

        var meta = await secretStore.SaveAsync(conn.Id, conn.KeyVaultSecretRef, creds with { RefreshToken = result.RefreshToken }, actorUserId, ct);
        conn.HasCredentials = meta.HasCredentials;
        conn.ClientIdDisplay = meta.ClientIdDisplay;
        conn.SecretHint = meta.SecretHint;
        conn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return new OAuthSignInResponse(conn.Id, true, result.HttpStatusCode, "Signed in. Polls now run as the account that signed in.");
    }

    /// <summary>
    /// Issue #141: reads one ServiceNow case's "comments and work notes" for its AI summary, through the connection
    /// that synced the case. The text is returned, never stored. Null if ServiceNow couldn't be read.
    /// </summary>
    public async Task<string?> ReadServiceNowCaseNotesAsync(PlatformDbContext db, string caseSysId, CancellationToken ct)
    {
        var connectionId = await db.ConnectorRecords.AsNoTracking()
            .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "cases" && r.ExternalId == caseSysId)
            .Select(r => (Guid?)r.ConnectionId)
            .FirstOrDefaultAsync(ct);
        var conn = connectionId is null ? null : await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == connectionId, ct);
        if (conn is null || adapterRegistry.Resolve(conn.PlatformType) is not { } adapter) return null;

        using var scope = scopeFactory.CreateScope();
        var creds = await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>().GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        // "case_notes" isn't a catalog dataset, so the adapter asks for exactly these fields.
        var result = await adapter.PollDatasetAsync(BuildContext(conn, creds), new ConnectorPollRequest(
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

    private ConnectorConnectionContext BuildContext(
        SharedPlatformConnection conn,
        ConnectorCredentials? creds)
        => new(
            ConnectionId: conn.Id,
            PlatformType: conn.PlatformType,
            BaseUrl: conn.BaseUrl ?? string.Empty,
            AuthMode: conn.AuthMode,
            TenantOrSiteKey: conn.TenantOrSiteKey,
            Credentials: creds,
            MetadataJson: conn.MetadataJson)
        {
            OnRefreshTokenRotated = creds is null
                ? null
                : (newRefreshToken, ct) => SaveRotatedRefreshTokenAsync(conn.Id, conn.KeyVaultSecretRef, creds, newRefreshToken, ct),
        };

    /// <summary>
    /// Keeps a refresh token the platform rotated. Uses its own scope so it never saves the poll's half-done changes.
    /// A failure is logged, not thrown: the poll itself still has a valid access token.
    /// </summary>
    private async Task SaveRotatedRefreshTokenAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        ConnectorCredentials creds,
        string newRefreshToken,
        CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var store = scope.ServiceProvider.GetService<IConnectorSecretStore>();
            if (store is null) return;
            await store.SaveAsync(connectionId, keyVaultSecretRef, creds with { RefreshToken = newRefreshToken }, null, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not store the rotated refresh token for connection {ConnectionId}: {Error}",
                connectionId, ScrubMessage(ex.Message, creds));
        }
    }

    private static IReadOnlyList<string>? ParseSelectedFields(string? json)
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

    private static string ResolveOutboundDatasetKey(string? entityTable)
    {
        if (string.IsNullOrWhiteSpace(entityTable)) return "cases";
        return entityTable.Trim().ToLowerInvariant() switch
        {
            "shared.cases" or "cases" => "cases",
            "shared.contacts" or "contacts" => "contacts",
            "shared.accounts" or "accounts" => "accounts",
            _ => entityTable.Trim()
        };
    }

    private static OutboundJobResultDto ToJobDto(
        PlatformOutboundSyncJob job,
        string? externalNumber,
        string message)
        => new(
            JobId: job.Id,
            ConnectionId: job.ConnectionId,
            EntityTable: job.EntityTable,
            EntityId: job.EntityId,
            Operation: job.Operation,
            Status: job.Status,
            ExternalId: job.ExternalId,
            ExternalNumber: externalNumber,
            RetryCount: job.RetryCount,
            NextAttemptAt: job.NextAttemptAt,
            Message: message);

    private void WakeNotifyEngineFireAndForget()
    {
        if (string.IsNullOrWhiteSpace(_notifyEngineUrl)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{_notifyEngineUrl}/api/outbox/process");
                if (!string.IsNullOrEmpty(_internalKey))
                {
                    req.Headers.Add("X-Internal-Key", _internalKey);
                }

                var client = httpClientFactory.CreateClient("notify-wake");
                using var _ = await client.SendAsync(req, cts.Token);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "NotifyEngine wake-up from ConnectorSyncWorker did not complete.");
            }
        });
    }

    private sealed class ConnectionRateLimiter(TimeProvider time)
    {
        private readonly object _gate = new();
        private readonly Queue<DateTimeOffset> _timestamps = new();

        public bool TryAcquire(int maxRequestsPerMinute)
        {
            var limit = Math.Clamp(maxRequestsPerMinute, 1, 6000);
            var now = time.GetUtcNow();
            var cutoff = now.AddMinutes(-1);

            lock (_gate)
            {
                while (_timestamps.Count > 0 && _timestamps.Peek() <= cutoff)
                {
                    _timestamps.Dequeue();
                }

                if (_timestamps.Count >= limit)
                {
                    return false;
                }

                _timestamps.Enqueue(now);
                return true;
            }
        }
    }
}
