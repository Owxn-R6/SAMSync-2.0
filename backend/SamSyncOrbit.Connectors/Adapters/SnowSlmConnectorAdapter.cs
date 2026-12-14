using System.Globalization;
using System.Text.Json;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

public sealed class SnowSlmConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    private const string DefaultTokenPath = "/oauth/token";

    public override string PlatformType => "SnowSLM";

    public override Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var testUrl = CombineUrl(ctx.BaseUrl, "/api/customers?$top=1");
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

        var key = request.DatasetKey.Trim().ToLowerInvariant();
        var endpoint = key switch
        {
            "customers" => $"/api/customers?$top={pageSize}",
            "health_metrics" => $"/api/health-metrics?$top={pageSize}",
            _ => $"/api/{Uri.EscapeDataString(key)}?$top={pageSize}"
        };

        if (!string.IsNullOrWhiteSpace(request.Watermark))
        {
            endpoint += $"&updatedSince={Uri.EscapeDataString(request.Watermark.Trim())}";
        }

        var currentUrl = CombineUrl(ctx.BaseUrl, endpoint);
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
            var arrayEl = ResolveJsonArray(doc.RootElement, "items", "customers", "value", "data", "results");
            if (arrayEl is not null)
            {
                foreach (var item in arrayEl.Value.EnumerateArray())
                {
                    var extId = TryGetJsonPropertyString(item, "customerId", "id", "serverName", "customerName");
                    if (string.IsNullOrWhiteSpace(extId))
                    {
                        continue;
                    }

                    var updatedAt = TryParseDateTimeOffset(TryGetJsonPropertyString(item, "updatedAt", "updated_at"));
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
            Message: $"Polled {records.Count} record(s) from SnowSLM dataset '{request.DatasetKey}'.");
    }
}
