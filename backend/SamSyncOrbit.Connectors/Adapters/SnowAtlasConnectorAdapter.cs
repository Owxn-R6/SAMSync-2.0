using System.Globalization;
using System.Text.Json;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

public sealed class SnowAtlasConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    private const string DefaultTokenPath = "/oauth/token";

    public override string PlatformType => "SnowAtlas";

    public override Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var testUrl = CombineUrl(ctx.BaseUrl, "/api/v1/tenants");
        return ExecuteTestGetAsync(ctx, testUrl, DefaultTokenPath, ct);
    }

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

        var selectedFields = ConnectorDatasetCatalog.ResolveSelectedFields(PlatformType, request.DatasetKey, request.SelectedFields);
        var pageSize = Math.Clamp(request.PageSize, 1, 1000);
        var maxPages = Math.Clamp(request.MaxPages, 1, 100);

        var initialPath = BuildInitialPath(ctx, request, pageSize);
        var currentUrl = CombineUrl(ctx.BaseUrl, initialPath);

        var records = new List<ConnectorPolledRecord>();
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

            var arrayEl = ResolveJsonArray(doc.RootElement, "items", "data", "tenants", "users", "devices", "results", "value");
            if (arrayEl is not null)
            {
                foreach (var item in arrayEl.Value.EnumerateArray())
                {
                    var extId = TryGetJsonPropertyString(item, "tenantId", "id", "username", "email", "slug");
                    if (string.IsNullOrWhiteSpace(extId))
                    {
                        continue;
                    }

                    var updatedAt = TryParseDateTimeOffset(TryGetJsonPropertyString(item, "updatedAt", "lastActiveAt", "updated_at"));
                    if (updatedAt.HasValue && (!maxUpdated.HasValue || updatedAt.Value > maxUpdated.Value))
                    {
                        maxUpdated = updatedAt.Value;
                        nextWatermark = maxUpdated.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                    }

                    records.Add(new ConnectorPolledRecord(
                        ExternalId: extId,
                        PayloadJson: ProjectJsonFields(item, selectedFields),
                        SourceUpdatedAt: updatedAt));
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                     string.Equals(request.DatasetKey, "devices_summary", StringComparison.OrdinalIgnoreCase))
            {
                var extId = TryGetJsonPropertyString(doc.RootElement, "tenantId", "id")
                    ?? ctx.TenantOrSiteKey
                    ?? ctx.ConnectionId.ToString("D");
                var updatedAt = TryParseDateTimeOffset(TryGetJsonPropertyString(doc.RootElement, "updatedAt", "updated_at")) ?? DateTimeOffset.UtcNow;
                nextWatermark = updatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

                records.Add(new ConnectorPolledRecord(
                    ExternalId: extId,
                    PayloadJson: ProjectJsonFields(doc.RootElement, selectedFields),
                    SourceUpdatedAt: updatedAt));
            }

            var nextLink = ExtractNextLinkFromJson(doc.RootElement);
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
            Message: $"Polled {records.Count} record(s) from SnowAtlas dataset '{request.DatasetKey}'.");
    }

    private static string BuildInitialPath(ConnectorConnectionContext ctx, ConnectorPollRequest request, int pageSize)
    {
        var key = request.DatasetKey.Trim().ToLowerInvariant();
        var basePath = key switch
        {
            "tenants" => "/api/v1/tenants",
            "devices_summary" => "/api/v1/devices/summary",
            "users" => "/api/v1/users",
            _ => $"/api/v1/{Uri.EscapeDataString(key)}"
        };

        var query = new List<string> { $"pageSize={pageSize}" };
        if (!string.IsNullOrWhiteSpace(ctx.TenantOrSiteKey) && key is "devices_summary" or "users")
        {
            query.Add($"tenantId={Uri.EscapeDataString(ctx.TenantOrSiteKey.Trim())}");
        }
        if (!string.IsNullOrWhiteSpace(request.Watermark))
        {
            query.Add($"updatedSince={Uri.EscapeDataString(request.Watermark.Trim())}");
        }

        return $"{basePath}?{string.Join("&", query)}";
    }
}
