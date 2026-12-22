using SamSyncOrbit.Connectors.Secrets;

namespace SamSyncOrbit.Connectors.Abstractions;

public sealed record ConnectorConnectionContext(
    Guid ConnectionId,
    string PlatformType,
    string BaseUrl,
    string AuthMode,
    string? TenantOrSiteKey,
    ConnectorCredentials? Credentials,
    string? MetadataJson = null)
{
    /// <summary>
    /// Called when the platform hands back a new refresh token (OAuthAuthorizationCode), so the caller can store it.
    /// Without it a rotated refresh token would be lost and the next poll would need a new sign-in.
    /// </summary>
    public Func<string, CancellationToken, Task>? OnRefreshTokenRotated { get; init; }
}

public sealed record ConnectorTestResult(
    bool Succeeded,
    int? HttpStatusCode,
    int LatencyMs,
    string Message,
    bool BlockedBySsrf = false,
    IReadOnlyList<ConnectorTestStep>? Steps = null,
    ConnectorTestPreview? Preview = null);

/// <summary>
/// A sample of what a test actually read, so an admin can see the connection pulls real data. Shown once, never stored.
/// Counts and names only: never device names, users or anything else personal.
/// </summary>
public sealed record ConnectorTestPreview(
    IReadOnlyList<ConnectorPreviewFigure> Figures,
    IReadOnlyList<ConnectorPreviewTable> Tables,
    IReadOnlyList<string> Problems);

public sealed record ConnectorPreviewFigure(string Label, string Value);

public sealed record ConnectorPreviewTable(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// One step of a step-by-step connection test (Snow Atlas checks each read permission in turn).
/// State: ok | bad | skip (nothing there to read). Required: the connection can't be used without it.
/// Text never holds the address, a key or the platform's own reply.
/// </summary>
public sealed record ConnectorTestStep(
    string Name,
    string? Permission,
    bool Required,
    string State,
    string Text);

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
    bool BlockedBySsrf = false,
    bool SendingDisabled = false);

/// <summary>Outcome of swapping a sign-in code for tokens. Only the refresh token is kept; the message never holds a token.</summary>
public sealed record OAuthCodeExchangeResult(
    bool Succeeded,
    int? HttpStatusCode,
    string? RefreshToken,
    string Message,
    bool BlockedBySsrf = false);
