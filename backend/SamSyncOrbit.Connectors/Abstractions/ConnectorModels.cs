using SamSyncOrbit.Connectors.Secrets;

namespace SamSyncOrbit.Connectors.Abstractions;

public sealed record ConnectorConnectionContext(
    Guid ConnectionId,
    string PlatformType,
    string BaseUrl,
    string AuthMode,
    string? TenantOrSiteKey,
    ConnectorCredentials? Credentials,
    string? MetadataJson = null);

public sealed record ConnectorTestResult(
    bool Succeeded,
    int? HttpStatusCode,
    int LatencyMs,
    string Message,
    bool BlockedBySsrf = false);

public sealed record ConnectorPollRequest(
    string DatasetKey,
    IReadOnlyList<string>? SelectedFields = null,
    string? Watermark = null,
    string? FilterConfigJson = null,
    int PageSize = 100,
    int MaxPages = 20);

public sealed record ConnectorPolledRecord(
    string ExternalId,
    string PayloadJson,
    DateTimeOffset? SourceUpdatedAt,
    bool IsEchoSkipped = false);

public sealed record ConnectorPollResult(
    bool Succeeded,
    IReadOnlyList<ConnectorPolledRecord> Records,
    string? NextWatermark,
    int? HttpStatusCode,
    string? Message = null,
    bool BlockedBySsrf = false,
    int SkippedEchoCount = 0);

public sealed record ConnectorOutboundRequest(
    Guid JobId,
    string EntityTable,
    Guid EntityId,
    string Operation,
    string? ExternalId,
    string PayloadJson,
    string? DatasetKey = null);

public sealed record ConnectorOutboundResult(
    bool Succeeded,
    string? ExternalId,
    string? ExternalNumber,
    int? HttpStatusCode,
    string? ResponseJson,
    string? Message = null,
    bool BlockedBySsrf = false);
