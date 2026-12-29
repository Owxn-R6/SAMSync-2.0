using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.SharedData;

namespace SamSync.Automation;

/// <summary>
/// The connector engine's entry point for the endpoints. The work is in ConnectorTester, ConnectorPoller and
/// OutboundSyncProcessor, which share one ConnectorSyncSupport, so a test, a poll and a send count against the same
/// per-connection rate limit and circuit breaker.
/// </summary>
public sealed class ConnectorSyncWorker
{
    public const int CircuitOpenFailureThreshold = 5;
    /// <summary>How long an open circuit waits before the poller tries the connection again.</summary>
    public static readonly TimeSpan CircuitRetryAfter = TimeSpan.FromMinutes(30);
    public const int MaxPushedRecords = 5000;
    public const int MaxPushedPayloadChars = 256 * 1024;

    /// <summary>Platforms whose data a separate job sends in (IngestPushedAsync); the poller never reads them.</summary>
    public static IReadOnlySet<string> PushOnlyPlatforms => ConnectorDatasetCatalog.PushOnlyPlatforms;

    public static bool IsPushOnlyPlatform(string? platformType) => ConnectorDatasetCatalog.IsPushOnlyPlatform(platformType);

    private readonly ConnectorTester _tester;
    private readonly ConnectorPoller _poller;
    private readonly OutboundSyncProcessor _outbound;

    public ConnectorSyncWorker(
        IServiceScopeFactory scopeFactory,
        IConnectorAdapterRegistry adapterRegistry,
        ConnectorUpsertPipeline upsertPipeline,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<ConnectorSyncWorker> logger,
        TimeProvider? timeProvider = null,
        IJobLock? jobLock = null)
    {
        var support = new ConnectorSyncSupport(scopeFactory, adapterRegistry, httpClientFactory, configuration, logger, timeProvider);
        _tester = new ConnectorTester(support);
        _poller = new ConnectorPoller(support, upsertPipeline, jobLock ?? new LocalJobLock());
        _outbound = new OutboundSyncProcessor(support);
    }

    public Task<ConnectorTestResponse?> TestConnectionAsync(Guid connectionId, string testMode = "Saved", string? triggeredBy = null, CancellationToken ct = default)
        => _tester.TestConnectionAsync(connectionId, testMode, triggeredBy, ct);

    public Task<ConnectorTestResponse> TestDraftAsync(TestDraftConnectorRequest request, CancellationToken ct = default)
        => _tester.TestDraftAsync(request, ct);

    public Task<BulkTestResponse> TestAllAsync(string? triggeredBy = null, bool includeDisabled = false, string? platformType = null, CancellationToken ct = default)
        => _tester.TestAllAsync(triggeredBy, includeDisabled, platformType, ct);

    public Task<OAuthSignInResponse?> ExchangeOAuthCodeAsync(Guid connectionId, string code, string redirectUri, Guid? actorUserId, CancellationToken ct = default)
        => _tester.ExchangeOAuthCodeAsync(connectionId, code, redirectUri, actorUserId, ct);

    public Task<PushedRecordsResult> IngestPushedAsync(PushedRecordsRequest request, CancellationToken ct = default)
        => _poller.IngestPushedAsync(request, ct);

    public Task<ConnectionPollResponse?> PollConnectionAsync(Guid connectionId, string? triggeredBy = null, CancellationToken ct = default)
        => _poller.PollConnectionAsync(connectionId, triggeredBy, ct);

    public Task<DatasetPollResultDto?> PollDatasetAsync(Guid datasetId, string? triggeredBy = null, CancellationToken ct = default)
        => _poller.PollDatasetAsync(datasetId, triggeredBy, ct);

    public Task<PollDueResponse> PollDueAsync(string? triggeredBy = null, CancellationToken ct = default)
        => _poller.PollDueAsync(triggeredBy, ct);

    public Task<string?> ReadServiceNowCaseNotesAsync(SamSyncDbContext db, string caseSysId, CancellationToken ct)
        => _poller.ReadServiceNowCaseNotesAsync(db, caseSysId, ct);

    public Task<CaseJournal> ReadServiceNowJournalAsync(SamSyncDbContext db, IReadOnlyCollection<string> caseSysIds, DateTimeOffset since, CancellationToken ct)
        => _poller.ReadServiceNowJournalAsync(db, caseSysIds, since, ct);

    public Task<OutboundProcessResponse> ProcessOutboundAsync(int batchSize = OutboundSyncProcessor.MaxOutboundBatchSize, CancellationToken ct = default)
        => _outbound.ProcessOutboundAsync(batchSize, ct);
}
