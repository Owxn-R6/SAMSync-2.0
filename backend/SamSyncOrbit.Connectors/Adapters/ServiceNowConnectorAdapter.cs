using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

public sealed partial class ServiceNowConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null,
    bool sendingEnabled = false)
    : ConnectorAdapterBase(urlValidator, httpClientFactory), IOAuthAuthorizationCodeAdapter
{
    public const string SyncOriginTag = "SAMSyncOrbit";
    private const string DefaultTokenPath = "/oauth_token.do";
    private static readonly TimeSpan WatermarkOverlap = TimeSpan.FromMinutes(2);

    public string AuthorizePath => "/oauth_auth.do";

    public Task<OAuthCodeExchangeResult> ExchangeAuthorizationCodeAsync(
        ConnectorConnectionContext ctx,
        string code,
        string redirectUri,
        CancellationToken ct = default)
        => ExchangeAuthorizationCodeCoreAsync(ctx, DefaultTokenPath, code, redirectUri, ct);

    public override string PlatformType => "ServiceNow";

    public override Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var testUrl = CombineUrl(ctx.BaseUrl, "/api/now/table/sys_user?sysparm_limit=1&sysparm_fields=sys_id");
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

        using var filterCfg = TryParseJsonConfig(request.FilterConfigJson);
        var table = ResolveTableName(request.DatasetKey, filterCfg);
        var customQuery = filterCfg is not null && filterCfg.RootElement.TryGetProperty("query", out var qEl) && qEl.ValueKind == JsonValueKind.String
            ? qEl.GetString()?.Trim()
            : null;
        int? echoWindowSeconds = filterCfg is not null &&
            filterCfg.RootElement.TryGetProperty("echoWindowSeconds", out var ewEl) &&
            ewEl.TryGetInt32(out var ewVal)
            ? ewVal
            : null;

        var fields = ConnectorDatasetCatalog.ResolveSelectedFields(PlatformType, request.DatasetKey, request.SelectedFields).ToList();
        if (fields.Count > 0)
        {
            if (!fields.Contains("sys_id", StringComparer.OrdinalIgnoreCase)) fields.Insert(0, "sys_id");
            if (!fields.Contains("sys_updated_on", StringComparer.OrdinalIgnoreCase)) fields.Add("sys_updated_on");
            if (string.Equals(request.DatasetKey?.Trim(), "cases", StringComparison.OrdinalIgnoreCase) &&
                !fields.Contains("u_samsync_sync_origin", StringComparer.OrdinalIgnoreCase))
            {
                fields.Add("u_samsync_sync_origin");
            }
        }

        var queryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(customQuery))
        {
            queryParts.Add(customQuery);
        }

        var since = TryParseDateTimeOffset(request.Watermark);
        if (since.HasValue)
        {
            // sys_updated_on has 1-second precision: re-read a little before the watermark (the upsert skips unchanged records)
            queryParts.Add($"sys_updated_on>={FormatUtcWatermarkOrNull(since.Value - WatermarkOverlap)}");
        }

        // A query with its own order keeps it (sys_journal_field has no sys_updated_on)
        if (customQuery?.Contains("ORDERBY", StringComparison.Ordinal) != true) queryParts.Add("ORDERBYsys_updated_on^ORDERBYsys_id");   // sys_id keeps same-second rows in place between pages
        var sysparmQuery = string.Join("^", queryParts);

        // display_value=all returns every field as {"value", "display_value"}: references keep their sys_id in "value"
        // (so accounts and cases still link up) and choice fields such as state and priority carry their label too.
        var pageSize = Math.Clamp(request.PageSize, 1, 1000);
        var maxPages = Math.Clamp(request.MaxPages, 1, 100);
        var offset = 0;

        var records = new List<ConnectorPolledRecord>();
        var recordIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        DateTimeOffset? rereadFrom = null;
        var skippedEchoCount = 0;
        DateTimeOffset? maxUpdatedAt = since;
        string? nextWatermark = FormatUtcWatermarkOrNull(maxUpdatedAt) ?? request.Watermark;
        int? lastStatusCode = null;
        string? explicitNextUrl = null;

        // Carry on past maxPages until past the old watermark, or an overlap holding more than maxPages of records would never move on
        for (var page = 0; page < maxPages || (page < 1000 && maxUpdatedAt <= since); page++)
        {
            string url;
            if (!string.IsNullOrWhiteSpace(explicitNextUrl))
            {
                url = explicitNextUrl;
                explicitNextUrl = null;
            }
            else
            {
                var fieldsParam = fields.Count > 0
                    ? $"&sysparm_fields={Uri.EscapeDataString(string.Join(",", fields))}"
                    : string.Empty;
                url = CombineUrl(
                    ctx.BaseUrl,
                    $"/api/now/table/{Uri.EscapeDataString(table)}?sysparm_query={Uri.EscapeDataString(sysparmQuery)}{fieldsParam}&sysparm_display_value=all&sysparm_exclude_reference_link=true&sysparm_limit={pageSize}&sysparm_offset={offset}");
            }

            var (ok, statusCode, body, headers, ssrf, err) = await SendValidatedAsync(ctx, HttpMethod.Get, url, token, null, ct);
            if (ssrf is not null)
            {
                return new ConnectorPollResult(false, records, nextWatermark, null, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true, SkippedEchoCount: skippedEchoCount);
            }
            if (!ok)
            {
                return new ConnectorPollResult(false, records, nextWatermark, statusCode == 0 ? null : statusCode, err, SkippedEchoCount: skippedEchoCount);
            }

            lastStatusCode = statusCode;
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var arrayEl = ResolveJsonArray(doc.RootElement, "result", "records", "items");
            if (arrayEl is null)
            {
                break;
            }

            var pageCount = 0;
            foreach (var item in arrayEl.Value.EnumerateArray())
            {
                pageCount++;
                var sysId = TryGetJsonPropertyString(item, "sys_id", "id");
                if (string.IsNullOrWhiteSpace(sysId))
                {
                    continue;
                }

                var updatedStr = TryGetJsonPropertyString(item, "sys_updated_on", "updated_at");
                var updatedAt = TryParseDateTimeOffset(updatedStr);

                if (updatedAt.HasValue && (!maxUpdatedAt.HasValue || updatedAt.Value > maxUpdatedAt.Value))
                {
                    maxUpdatedAt = updatedAt.Value;
                    nextWatermark = maxUpdatedAt.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                }

                if (IsEchoRecord(item, updatedAt, echoWindowSeconds))
                {
                    skippedEchoCount++;
                    continue;
                }

                var record = new ConnectorPolledRecord(
                    ExternalId: sysId,
                    PayloadJson: item.GetRawText(),
                    SourceUpdatedAt: updatedAt);
                if (recordIndex.TryGetValue(sysId, out var seenAt))
                {
                    // Seen twice: it moved while we paged, so another record slid back a page unread. Start the next poll from where it was
                    // shortcut: not seen if maxPages ends the read before the record turns up again; page by keyset if that ever bites
                    var was = records[seenAt].SourceUpdatedAt;
                    if (was.HasValue && (!rereadFrom.HasValue || was < rereadFrom)) rereadFrom = was;
                    records[seenAt] = record;
                    continue;
                }

                recordIndex[sysId] = records.Count;
                records.Add(record);
            }

            var headerNext = ExtractNextLinkHeader(headers);
            if (!string.IsNullOrWhiteSpace(headerNext))
            {
                try
                {
                    explicitNextUrl = ResolveNextPageUrl(ctx.BaseUrl, headerNext);
                }
                catch (ConnectorSsrfException ex)
                {
                    return new ConnectorPollResult(false, records, nextWatermark, null, ScrubForContext(ex.Message, ctx.Credentials), BlockedBySsrf: true, SkippedEchoCount: skippedEchoCount);
                }
                continue;
            }

            if (pageCount < pageSize)
            {
                break;
            }

            offset += pageSize;
        }

        if (rereadFrom < maxUpdatedAt) nextWatermark = FormatUtcWatermarkOrNull(rereadFrom);

        return new ConnectorPollResult(
            Succeeded: true,
            Records: records,
            NextWatermark: nextWatermark,
            HttpStatusCode: lastStatusCode ?? 200,
            Message: $"Polled {records.Count} record(s) from ServiceNow table '{table}'.",
            SkippedEchoCount: skippedEchoCount);
    }

    public override async Task<ConnectorOutboundResult> PushOutboundAsync(
        ConnectorConnectionContext ctx,
        ConnectorOutboundRequest request,
        CancellationToken ct = default)
    {
        // Issue #21: NOTHING is written to ServiceNow. The app registers this adapter without sendingEnabled and no
        // setting or connection can turn it on; only a code change can, once Softcat has said yes.
        if (!sendingEnabled)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, null, null,
                "Not sent: sending to ServiceNow is disabled.", SendingDisabled: true);
        }

        try
        {
            await UrlValidator.ValidateAsync(ctx.BaseUrl, ct);
        }
        catch (ConnectorSsrfException ex)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, null, null, ScrubForContext(ex.Message, ctx.Credentials), BlockedBySsrf: true);
        }

        var isUpdate = string.Equals(request.Operation, "Update", StringComparison.OrdinalIgnoreCase);
        if (isUpdate && string.IsNullOrWhiteSpace(request.ExternalId))
        {
            return new ConnectorOutboundResult(false, null, null, null, null, "ServiceNow Update operation requires ExternalId (sys_id).");
        }

        var (token, tokenSsrf, tokenErr, tokenStatus) = await ResolveAuthAsync(ctx, DefaultTokenPath, ct);
        if (tokenSsrf is not null)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, tokenStatus, null, ScrubForContext(tokenSsrf.Message, ctx.Credentials), BlockedBySsrf: true);
        }
        if (tokenErr is not null)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, tokenStatus, null, tokenErr);
        }

        var table = ResolveOutboundTable(request.DatasetKey);
        var path = isUpdate
            ? $"/api/now/table/{Uri.EscapeDataString(table)}/{Uri.EscapeDataString(request.ExternalId!.Trim())}"
            : $"/api/now/table/{Uri.EscapeDataString(table)}";
        var targetUrl = CombineUrl(ctx.BaseUrl, path);

        JsonObject payloadObj;
        try
        {
            payloadObj = string.IsNullOrWhiteSpace(request.PayloadJson)
                ? new JsonObject()
                : JsonNode.Parse(request.PayloadJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, null, null, "Outbound PayloadJson must be a valid JSON object.");
        }

        // Keep the caller's label (ORBIT sends ORBIT|<problem>, issue #369); echoes are spotted by u_samsync_sync_origin instead.
        // Only a new case gets one: an update without its own would wipe the label the case was raised with (issue #447)
        if (payloadObj["correlation_id"] is not JsonValue given || string.IsNullOrWhiteSpace(given.ToString()))
        {
            if (isUpdate) payloadObj.Remove("correlation_id");
            else payloadObj["correlation_id"] = $"samsync:{request.JobId:D}";
        }
        payloadObj["u_samsync_sync_origin"] = SyncOriginTag;

        var method = isUpdate ? HttpMethod.Patch : HttpMethod.Post;
        using var content = new StringContent(payloadObj.ToJsonString(), Encoding.UTF8, "application/json");
        var (ok, statusCode, body, _, ssrf, err) = await SendValidatedAsync(ctx, method, targetUrl, token, content, ct);

        if (ssrf is not null)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, null, null, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true);
        }

        if (!ok)
        {
            return new ConnectorOutboundResult(false, request.ExternalId, null, statusCode == 0 ? null : statusCode, null, err);
        }

        string? sysId = request.ExternalId;
        string? number = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                var resultEl = doc.RootElement.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.Object
                    ? res
                    : doc.RootElement;
                sysId = TryGetJsonPropertyString(resultEl, "sys_id") ?? sysId;
                number = TryGetJsonPropertyString(resultEl, "number");
            }
        }
        catch (JsonException)
        {
            // Keep HTTP success if response body is non-JSON or minimal
        }

        return new ConnectorOutboundResult(
            Succeeded: true,
            ExternalId: sysId,
            ExternalNumber: number,
            HttpStatusCode: statusCode,
            ResponseJson: string.IsNullOrWhiteSpace(body) ? null : body,
            Message: $"ServiceNow {method.Method} succeeded (HTTP {statusCode}).");
    }

    public static string FormatServiceNowUtcWatermark(string rawWatermark)
    {
        var dto = TryParseDateTimeOffset(rawWatermark);
        return dto.HasValue
            ? dto.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    private static string? FormatUtcWatermarkOrNull(DateTimeOffset? dto)
        => dto?.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string ResolveTableName(string datasetKey, JsonDocument? filterCfg)
    {
        if (filterCfg is not null &&
            filterCfg.RootElement.TryGetProperty("table", out var tableEl) &&
            tableEl.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(tableEl.GetString()))
        {
            return tableEl.GetString()!.Trim();
        }

        return datasetKey.Trim().ToLowerInvariant() switch
        {
            "accounts" => "customer_account",
            "contacts" => "customer_contact",
            "cases" => "sn_customerservice_case",
            _ => datasetKey.Trim(),
        };
    }

    private static string ResolveOutboundTable(string? datasetKey)
    {
        if (string.IsNullOrWhiteSpace(datasetKey) ||
            string.Equals(datasetKey.Trim(), "cases", StringComparison.OrdinalIgnoreCase))
        {
            return "sn_customerservice_case";
        }

        return datasetKey.Trim();
    }

    private static bool IsEchoRecord(JsonElement item, DateTimeOffset? updatedAt, int? echoWindowSeconds)
    {
        var syncOrigin = TryGetJsonPropertyString(item, "u_samsync_sync_origin");
        if (!string.Equals(syncOrigin, SyncOriginTag, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (echoWindowSeconds is > 0 && updatedAt.HasValue)
        {
            var age = DateTimeOffset.UtcNow - updatedAt.Value;
            return age <= TimeSpan.FromSeconds(echoWindowSeconds.Value);
        }

        return true;
    }

    private static string? ExtractNextLinkHeader(HttpResponseHeaders? headers)
    {
        if (headers is null || !headers.TryGetValues("Link", out var values))
        {
            return null;
        }

        foreach (var header in values)
        {
            var match = NextLinkHeaderRegex().Match(header);
            if (match.Success)
            {
                return match.Groups[1].Value.Trim();
            }
        }

        return null;
    }

    [GeneratedRegex(@"<([^>]+)>\s*;\s*rel\s*=\s*""?next""?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NextLinkHeaderRegex();
}
