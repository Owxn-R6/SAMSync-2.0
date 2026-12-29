using System.Globalization;
using System.Text.Json;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

public sealed class GenericRestOAuth2ConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null,
    string platformType = "CustomRest")
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    private const string DefaultTokenPath = "/oauth/token";

    public override string PlatformType { get; } = platformType;

    public override async Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var cfg = ReadConfig(ctx.MetadataJson, null);
        var defaultPath = string.Equals(ctx.PlatformType, "FlexeraOne", StringComparison.OrdinalIgnoreCase)
            ? "/api/v1/inventory"
            : "/api/health";
        var testPath = cfg.TestPath ?? cfg.EndpointPath ?? defaultPath;
        var testUrl = CombineUrl(ctx.BaseUrl, testPath);
        var result = await ExecuteTestGetAsync(ctx, testUrl, DefaultTokenPath, ct);
        if (!result.Succeeded || cfg.EndpointPath is null) return result;   // without one the test cannot know where the records are

        var warning = await MissingIdWarningAsync(ctx, cfg, ct);
        return warning is null
            ? result
            : result with { Message = $"{result.Message} Warning: {warning}", Preview = new ConnectorTestPreview([], [], [warning]) };
    }

    /// <summary>Reads the first page of records and says how many a poll would skip for having no id. Only counts, never data.</summary>
    private async Task<string?> MissingIdWarningAsync(ConnectorConnectionContext ctx, RestEndpointConfig cfg, CancellationToken ct)
    {
        try
        {
            var (token, _, tokenErr, _) = await ResolveAuthAsync(ctx, DefaultTokenPath, ct);
            if (tokenErr is not null) return null;
            var url = CombineUrl(ctx.BaseUrl, cfg.EndpointPath!);
            var (ok, _, body, _, _, _) = await SendValidatedAsync(ctx, HttpMethod.Get, url, token, null, ct);
            if (!ok) return null;
            using var doc = JsonDocument.Parse(body);
            if (ResolveItems(doc.RootElement, cfg) is not { } items) return null;
            var all = items.EnumerateArray().ToList();
            var missing = all.Count(item => ExternalIdOf(item, cfg) is null);
            return missing == 0 ? null : $"{missing} of {all.Count} item(s) have no id and will be skipped. Set externalIdField in the extra settings.";
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;   // the connection itself has already tested fine
        }
    }

    private static string DefaultEndpointPath(string? platformType)
        => string.Equals(platformType, "FlexeraOne", StringComparison.OrdinalIgnoreCase) ? "/api/v1/inventory" : "/api/records";

    private static JsonElement? ResolveItems(JsonElement root, RestEndpointConfig cfg)
        => ResolveJsonArray(root, string.IsNullOrWhiteSpace(cfg.ItemsJsonPath)
            ? ["items", "data", "results", "records", "value"]
            : [cfg.ItemsJsonPath, "items", "data", "results", "records", "value"]);

    private static string? ExternalIdOf(JsonElement item, RestEndpointConfig cfg)
        => !string.IsNullOrWhiteSpace(cfg.ExternalIdField)
            ? TryGetJsonPropertyString(item, cfg.ExternalIdField, "id", "externalId", "orgId", "key")
            : TryGetJsonPropertyString(item, "id", "externalId", "orgId", "sys_id", "key");

    public override async Task<ConnectorPollResult> PollDatasetAsync(
        ConnectorConnectionContext ctx,
        ConnectorPollRequest request,
        CancellationToken ct = default)
    {
        try
        {
            await UrlValidator.ValidateAsync(ctx.BaseUrl, ct);
        }
        catch (ConnectorSsrfException ex)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null, ScrubForContext(ex.Message, ctx.Credentials), BlockedBySsrf: true);
        }

        var (token, tokenSsrf, tokenErr, tokenStatus) = await ResolveAuthAsync(ctx, DefaultTokenPath, ct);
        if (tokenSsrf is not null)
        {
            return new ConnectorPollResult(false, [], request.Watermark, tokenStatus, ScrubForContext(tokenSsrf.Message, ctx.Credentials), BlockedBySsrf: true);
        }
        if (tokenErr is not null)
        {
            return new ConnectorPollResult(false, [], request.Watermark, tokenStatus, tokenErr);
        }

        var cfg = ReadConfig(ctx.MetadataJson, request.FilterConfigJson);
        var effectivePlatform = string.IsNullOrWhiteSpace(ctx.PlatformType) ? PlatformType : ctx.PlatformType;
        var isFlexera = string.Equals(effectivePlatform, "FlexeraOne", StringComparison.OrdinalIgnoreCase);

        var endpointPath = cfg.EndpointPath ?? DefaultEndpointPath(effectivePlatform);
        if (!string.IsNullOrWhiteSpace(request.Watermark) && !string.IsNullOrWhiteSpace(cfg.WatermarkParam))
        {
            var sep = endpointPath.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            endpointPath = $"{endpointPath}{sep}{Uri.EscapeDataString(cfg.WatermarkParam)}={Uri.EscapeDataString(request.Watermark.Trim())}";
        }

        var selectedFields = ConnectorDatasetCatalog.ResolveSelectedFields(effectivePlatform, request.DatasetKey, request.SelectedFields);
        var maxPages = Math.Clamp(request.MaxPages, 1, 100);
        var currentUrl = CombineUrl(ctx.BaseUrl, endpointPath);

        var records = new List<ConnectorPolledRecord>();
        var skippedNoId = 0;
        DateTimeOffset? maxUpdated = TryParseDateTimeOffset(request.Watermark);
        string? nextWatermark = maxUpdated?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? request.Watermark;
        int? lastStatusCode = null;

        for (var page = 0; page < maxPages && !string.IsNullOrWhiteSpace(currentUrl); page++)
        {
            var (ok, statusCode, body, _, ssrf, err) = await SendValidatedAsync(ctx, HttpMethod.Get, currentUrl, token, null, ct);
            if (ssrf is not null)
            {
                return new ConnectorPollResult(false, records, nextWatermark, null, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true);
            }
            if (!ok)
            {
                return new ConnectorPollResult(false, records, nextWatermark, statusCode == 0 ? null : statusCode, err);
            }

            lastStatusCode = statusCode;
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);

            var arrayEl = ResolveItems(doc.RootElement, cfg);
            if (arrayEl is not null)
            {
                foreach (var item in arrayEl.Value.EnumerateArray())
                {
                    // Never an id made from the item's position: the next poll would put another item's data on it
                    var extId = ExternalIdOf(item, cfg);
                    if (extId is null)
                    {
                        skippedNoId++;
                        continue;
                    }

                    var updatedStr = !string.IsNullOrWhiteSpace(cfg.UpdatedAtField)
                        ? TryGetJsonPropertyString(item, cfg.UpdatedAtField, "updatedAt", "updated_at", "lastModified")
                        : TryGetJsonPropertyString(item, "updatedAt", "updated_at", "lastModified", "sys_updated_on");

                    var updatedAt = TryParseDateTimeOffset(updatedStr);
                    if (updatedAt.HasValue && (!maxUpdated.HasValue || updatedAt.Value > maxUpdated.Value))
                    {
                        maxUpdated = updatedAt.Value;
                        nextWatermark = maxUpdated.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                    }

                    var projected = isFlexera
                        ? ProjectJsonFields(item, selectedFields)
                        : item.GetRawText();

                    records.Add(new ConnectorPolledRecord(
                        ExternalId: extId,
                        PayloadJson: projected,
                        SourceUpdatedAt: updatedAt));
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var extId = TryGetJsonPropertyString(doc.RootElement, cfg.ExternalIdField ?? "orgId", "id", "externalId")
                    ?? ctx.TenantOrSiteKey
                    ?? ctx.ConnectionId.ToString("D");
                var updatedAt = TryParseDateTimeOffset(TryGetJsonPropertyString(doc.RootElement, cfg.UpdatedAtField ?? "updatedAt", "updated_at"));
                if (updatedAt.HasValue)
                {
                    nextWatermark = updatedAt.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                }

                records.Add(new ConnectorPolledRecord(
                    ExternalId: extId,
                    PayloadJson: isFlexera ? ProjectJsonFields(doc.RootElement, selectedFields) : doc.RootElement.GetRawText(),
                    SourceUpdatedAt: updatedAt));
            }

            var nextLink = ExtractNextLinkFromJson(doc.RootElement, cfg.NextLinkField);
            try
            {
                currentUrl = string.IsNullOrWhiteSpace(nextLink)
                    ? string.Empty
                    : ResolveNextPageUrl(ctx.BaseUrl, nextLink);
            }
            catch (ConnectorSsrfException ex)
            {
                return new ConnectorPollResult(false, records, nextWatermark, null, ScrubForContext(ex.Message, ctx.Credentials), BlockedBySsrf: true);
            }
        }

        return new ConnectorPollResult(
            Succeeded: true,
            Records: records,
            NextWatermark: nextWatermark,
            HttpStatusCode: lastStatusCode ?? 200,
            Message: $"Polled {records.Count} record(s) from {effectivePlatform} dataset '{request.DatasetKey}'."
                + (skippedNoId > 0 ? $" Skipped {skippedNoId} item(s) with no id." : string.Empty));
    }

    private sealed record RestEndpointConfig(
        string? EndpointPath,
        string? TestPath,
        string? ItemsJsonPath,
        string? ExternalIdField,
        string? UpdatedAtField,
        string? WatermarkParam,
        string? NextLinkField);

    private static RestEndpointConfig ReadConfig(string? metadataJson, string? filterConfigJson)
    {
        string? endpointPath = null;
        string? testPath = null;
        string? itemsJsonPath = null;
        string? externalIdField = null;
        string? updatedAtField = null;
        string? watermarkParam = "updatedSince";
        string? nextLinkField = null;

        void Apply(string? raw)
        {
            using var doc = TryParseJsonConfig(raw);
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return;
            var r = doc.RootElement;
            endpointPath = TryGetJsonPropertyString(r, "endpointPath", "path") ?? endpointPath;
            testPath = TryGetJsonPropertyString(r, "testPath") ?? testPath;
            itemsJsonPath = TryGetJsonPropertyString(r, "itemsJsonPath", "rootArrayProperty", "itemsPath") ?? itemsJsonPath;
            externalIdField = TryGetJsonPropertyString(r, "externalIdField", "idField") ?? externalIdField;
            updatedAtField = TryGetJsonPropertyString(r, "updatedAtField") ?? updatedAtField;
            watermarkParam = TryGetJsonPropertyString(r, "watermarkParam") ?? watermarkParam;
            nextLinkField = TryGetJsonPropertyString(r, "nextLinkField") ?? nextLinkField;
        }

        Apply(metadataJson);
        Apply(filterConfigJson);

        return new RestEndpointConfig(
            endpointPath,
            testPath,
            itemsJsonPath,
            externalIdField,
            updatedAtField,
            watermarkParam,
            nextLinkField);
    }
}
