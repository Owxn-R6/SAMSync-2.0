using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;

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
