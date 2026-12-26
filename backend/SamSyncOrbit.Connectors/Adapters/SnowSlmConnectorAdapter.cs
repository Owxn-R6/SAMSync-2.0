using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

/// <summary>
/// Snow License Manager (SLM 9 / SPE) connector, modelled after Snow Atlas:
/// - Test: checks Sign in, Customers, Devices and scans, Users, Applications, and Licences step by step,
///   then returns a read-only preview of counts, agent versions, OS families, and licences (never device names or users).
/// - Poll (technical_health): builds one canonical snapshot per customer (Dedicated or Shared SPE) for ORBIT to score.
/// - Poll (customers / legacy health_metrics): kept for backward compatibility and server/customer discovery.
/// - Read-only: nothing is ever written to Snow License Manager.
/// </summary>
public sealed partial class SnowSlmConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    private const string DefaultTokenPath = "/oauth/token";
    private const int MaxPreviewRows = 10;
    private const int MaxLicencePages = 5;
    private const int LicencePageSize = 500;
    private const int DefaultHealthPageSize = 500;
    private const int TestPreviewMaxPages = 2;

    public override string PlatformType => "SnowSLM";

    /// <summary>Optional pause between requests for rate-sensitive SLM servers. Defaults to 0 ms.</summary>
    public int SpacingMs { get; init; }

    public override Task<ConnectorOutboundResult> PushOutboundAsync(
        ConnectorConnectionContext ctx,
        ConnectorOutboundRequest request,
        CancellationToken ct = default)
        => Task.FromResult(new ConnectorOutboundResult(
            Succeeded: false,
            ExternalId: null,
            ExternalNumber: null,
            HttpStatusCode: null,
            ResponseJson: null,
            Message: "Snow License Manager is read-only. Nothing is ever written to it."));

    public override async Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var settings = SnowSlmConnectionSettings.Read(ctx.MetadataJson);
        var explicitCid = NullIfBlank(ctx.TenantOrSiteKey);

        try
        {
            await UrlValidator.ValidateAsync(ctx.BaseUrl, ct);
        }
        catch (ConnectorSsrfException)
        {
            sw.Stop();
            var msg = FormatStepError(0, isNotJson: false, isSsrf: true, "the SLM server");
            return new ConnectorTestResult(
                Succeeded: false,
                HttpStatusCode: null,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Message: msg,
                BlockedBySsrf: true,
                Steps: [new ConnectorTestStep("Sign in", "API Users role", true, "bad", msg)]);
        }

        if (explicitCid is not null && !SnowSlmConnectionSettings.IsValidCustomerId(explicitCid))
        {
            sw.Stop();
            const string msg = "That Customer ID (CID) has characters it shouldn't. Use letters, digits, dots, dashes or underscores.";
            return new ConnectorTestResult(
                Succeeded: false,
                HttpStatusCode: null,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Message: msg,
                Steps: [new ConnectorTestStep("Customers", "Customers read", true, "bad", msg)]);
        }

        var (token, tokenSsrf, tokenErr, tokenStatus) = await ResolveAuthAsync(ctx, DefaultTokenPath, ct);
        if (tokenSsrf is not null)
        {
            sw.Stop();
            var msg = FormatStepError(0, isNotJson: false, isSsrf: true, "the sign-in endpoint");
            return new ConnectorTestResult(
                Succeeded: false,
                HttpStatusCode: tokenStatus,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Message: msg,
                BlockedBySsrf: true,
                Steps: [new ConnectorTestStep("Sign in", "API Users role", true, "bad", msg)]);
        }
        if (tokenErr is not null)
        {
            sw.Stop();
            var msg = ScrubForContext(tokenErr, ctx.Credentials);
            return new ConnectorTestResult(
                Succeeded: false,
                HttpStatusCode: tokenStatus,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Message: msg,
                Steps: [new ConnectorTestStep("Sign in", "API Users role", true, "bad", msg)]);
        }

        var steps = new List<ConnectorTestStep>();

        // 1. Sign in
        var signInUrl = BuildSlmUrl(ctx.BaseUrl, settings.CustomersPath, "$top=1", settings.UseFormatQuery);
        var signInRes = await SendSlmGetAsync(ctx, token, signInUrl, ct);
        if (!signInRes.Succeeded)
        {
            sw.Stop();
            var msg = FormatStepError(signInRes.StatusCode, signInRes.NotJson, signInRes.BlockedBySsrf, "sign in");
            steps.Add(new ConnectorTestStep("Sign in", "API Users role", true, "bad", msg));
            return new ConnectorTestResult(
                Succeeded: false,
                HttpStatusCode: signInRes.StatusCode == 0 ? null : signInRes.StatusCode,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Message: Summarise(steps),
                BlockedBySsrf: signInRes.BlockedBySsrf,
                Steps: steps);
        }

        steps.Add(new ConnectorTestStep("Sign in", "API Users role", true, "ok", "Credentials accepted"));

        // 2. Customers
        var customers = new List<SlmCustomerInfo>();
        var customersUrl = BuildSlmUrl(ctx.BaseUrl, settings.CustomersPath, "$top=100", settings.UseFormatQuery);
        var custRes = await SendSlmGetAsync(ctx, token, customersUrl, ct);
        if (!custRes.Succeeded)
        {
            var msg = FormatStepError(custRes.StatusCode, custRes.NotJson, custRes.BlockedBySsrf, "customers");
            steps.Add(new ConnectorTestStep("Customers", "Customers read", true, "bad", msg));
        }
        else
        {
            using var custDoc = JsonDocument.Parse(custRes.Body);
            customers = ExtractCustomers(custDoc.RootElement);
            var matchedExplicit = explicitCid is not null
                ? customers.FirstOrDefault(c => string.Equals(c.CustomerId, explicitCid, StringComparison.OrdinalIgnoreCase))
                : null;

            if (explicitCid is not null && customers.Count > 0 && matchedExplicit is null)
            {
                steps.Add(new ConnectorTestStep(
                    "Customers",
                    "Customers read",
                    false,
                    "ok",
                    $"{customers.Count} customer{(customers.Count == 1 ? "" : "s")} returned; testing CID {explicitCid}"));
            }
            else if (customers.Count == 0)
            {
                steps.Add(new ConnectorTestStep(
                    "Customers",
                    "Customers read",
                    false,
                    "skip",
                    explicitCid is not null ? $"None listed; testing CID {explicitCid}" : "None returned"));
            }
            else
            {
                var names = customers
                    .Select(c => string.IsNullOrWhiteSpace(c.CustomerName) ? c.CustomerId : c.CustomerName)
                    .Take(4);
                var suffix = customers.Count > 4 ? "…" : string.Empty;
                steps.Add(new ConnectorTestStep(
                    "Customers",
                    "Customers read",
                    false,
                    "ok",
                    $"{customers.Count} customer{(customers.Count == 1 ? "" : "s")}: {string.Join(", ", names)}{suffix}"));
            }
        }

        // Choose target CID for customer-scoped checks
        var targetCustomer = ResolveTargetCustomer(explicitCid, customers);
        var cid = targetCustomer.CustomerId;

        // 3. Devices and scans
        var compPath = SnowSlmConnectionSettings.FormatCustomerPath(settings.ComputersPath, cid);
        var compUrl = BuildSlmUrl(ctx.BaseUrl, compPath, "$top=1&$inlinecount=allpages", settings.UseFormatQuery);
        var compRes = await SendSlmGetAsync(ctx, token, compUrl, ct);
        if (!compRes.Succeeded)
        {
            var msg = FormatStepError(compRes.StatusCode, compRes.NotJson, compRes.BlockedBySsrf, "computers");
            steps.Add(new ConnectorTestStep("Devices and scans", "Computers read", true, "bad", msg));
        }
        else
        {
            using var compDoc = JsonDocument.Parse(compRes.Body);
            var items = ExtractItems(compDoc.RootElement);
            var count = ExtractTotalCount(compDoc.RootElement, items.Count);
            steps.Add(new ConnectorTestStep(
                "Devices and scans",
                "Computers read",
                true,
                "ok",
                $"{count.ToString("N0", CultureInfo.InvariantCulture)} device{(count == 1 ? "" : "s")}"));
        }

        // 4. Users (optional)
        var usersCount = await ProbeCountStepAsync(
            ctx, token, settings.UsersPath, cid, settings.UseFormatQuery,
            steps, "Users", "Users read", "user", "users", ct);

        // 5. Applications (optional)
        var appsCount = await ProbeCountStepAsync(
            ctx, token, settings.ApplicationsPath, cid, settings.UseFormatQuery,
            steps, "Applications", "Applications read", "application", "applications", ct);

        // 6. Licences (optional)
        var licencesCount = await ProbeCountStepAsync(
            ctx, token, settings.LicensesPath, cid, settings.UseFormatQuery,
            steps, "Licences", "Licenses read", "licence", "licences", ct);

        ConnectorTestPreview? preview = null;
        if (steps.All(s => !s.Required || s.State == "ok"))
        {
            var snap = await BuildCustomerSnapshotAsync(
                ctx, token, settings, targetCustomer,
                pageSizeOverride: DefaultHealthPageSize,
                maxPagesOverride: TestPreviewMaxPages,
                includeLicencesDetail: licencesCount is > 0,
                preloadedUsersCount: usersCount,
                preloadedAppsCount: appsCount,
                preloadedLicencesCount: licencesCount,
                steps: steps,
                ct: ct);
            preview = BuildPreview(snap, targetCustomer, customers, settings.ReportingDays);
        }

        sw.Stop();
        return new ConnectorTestResult(
            Succeeded: steps.All(s => !s.Required || s.State == "ok"),
            HttpStatusCode: signInRes.StatusCode == 0 ? null : signInRes.StatusCode,
            LatencyMs: (int)sw.ElapsedMilliseconds,
            Message: Summarise(steps),
            BlockedBySsrf: steps.Any(s => s.State == "bad" && s.Text.Contains("outbound URL policy", StringComparison.OrdinalIgnoreCase)),
            Steps: steps,
            Preview: preview);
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

        var settings = SnowSlmConnectionSettings.Read(ctx.MetadataJson);
        var key = (request.DatasetKey ?? string.Empty).Trim().ToLowerInvariant();

        if (key == SnowSlmDatasets.TechnicalHealth)
        {
            return await PollTechnicalHealthAsync(ctx, token, settings, request, ct);
        }

        if (key == SnowSlmDatasets.Customers)
        {
            return await PollCustomersDatasetAsync(ctx, token, settings, request, ct);
        }

        return await PollLegacyDatasetAsync(ctx, token, settings, request, key, ct);
    }

    private async Task<ConnectorPollResult> PollTechnicalHealthAsync(
        ConnectorConnectionContext ctx,
        string? token,
        SnowSlmConnectionSettings settings,
        ConnectorPollRequest request,
        CancellationToken ct)
    {
        var explicitCid = NullIfBlank(ctx.TenantOrSiteKey);
        if (explicitCid is not null && !SnowSlmConnectionSettings.IsValidCustomerId(explicitCid))
        {
            return new ConnectorPollResult(
                false, [], request.Watermark, null,
                "Invalid Customer ID (CID) on the SnowSLM connection.");
        }

        // Fetch customer catalog to resolve names (and enumerate all customers on Shared SPE / blank CID)
        var customers = new List<SlmCustomerInfo>();
        var custUrl = BuildSlmUrl(ctx.BaseUrl, settings.CustomersPath, $"$top={settings.MaxCustomers}", settings.UseFormatQuery);
        var custRes = await SendSlmGetAsync(ctx, token, custUrl, ct);
        if (custRes.BlockedBySsrf)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null,
                FormatStepError(0, false, true, "customers"), BlockedBySsrf: true);
        }

        if (custRes.Succeeded)
        {
            using var doc = JsonDocument.Parse(custRes.Body);
            customers = ExtractCustomers(doc.RootElement);
        }
        else if (explicitCid is null)
        {
            return new ConnectorPollResult(
                false, [], request.Watermark, custRes.StatusCode == 0 ? null : custRes.StatusCode,
                FormatStepError(custRes.StatusCode, custRes.NotJson, false, "customers"));
        }

        List<SlmCustomerInfo> targets;
        if (explicitCid is not null)
        {
            var found = customers.FirstOrDefault(c => string.Equals(c.CustomerId, explicitCid, StringComparison.OrdinalIgnoreCase));
            targets = [found ?? new SlmCustomerInfo(explicitCid, explicitCid, null)];
        }
        else if (customers.Count > 0)
        {
            targets = customers.Take(settings.MaxCustomers).ToList();
        }
        else
        {
            targets = [new SlmCustomerInfo("1", "Default customer", null)];
        }

        var pageSize = request.PageSize is > 0 and <= 500 && request.PageSize != 100
            ? Math.Max(1, request.PageSize)
            : DefaultHealthPageSize;
        var maxPages = settings.MaxPages;

        var records = new List<ConnectorPolledRecord>(targets.Count);
        var latestAt = DateTimeOffset.MinValue;
        var errorsList = new List<string>();
        var blockedBySsrf = false;

        foreach (var target in targets)
        {
            var snap = await BuildCustomerSnapshotAsync(
                ctx, token, settings, target,
                pageSizeOverride: pageSize,
                maxPagesOverride: maxPages,
                includeLicencesDetail: settings.ReadLicences,
                preloadedUsersCount: null,
                preloadedAppsCount: null,
                preloadedLicencesCount: null,
                steps: null,
                ct: ct);

            if (snap.BlockedBySsrf)
            {
                blockedBySsrf = true;
                errorsList.Add($"{target.CustomerId}: blocked by outbound URL policy");
                break;
            }

            if (snap.InventoryFailed)
            {
                var reason = snap.Errors.TryGetValue("inventory", out var invErr) ? invErr : "Could not read computers";
                errorsList.Add($"{target.CustomerId}: {reason}");
                continue;
            }

            if (snap.CheckedAt > latestAt) latestAt = snap.CheckedAt;

            records.Add(new ConnectorPolledRecord(
                ExternalId: target.CustomerId,
                PayloadJson: snap.ToJsonString(),
                SourceUpdatedAt: snap.CheckedAt));
        }

        if (blockedBySsrf)
        {
            return new ConnectorPollResult(false, records, request.Watermark, null,
                FormatStepError(0, false, true, "computers"), BlockedBySsrf: true);
        }

        if (records.Count == 0 && errorsList.Count > 0)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null,
                $"Couldn't read SLM health data: {string.Join("; ", errorsList.Take(3))}");
        }

        var nextWatermark = latestAt > DateTimeOffset.MinValue
            ? latestAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)
            : request.Watermark;

        return new ConnectorPollResult(
            Succeeded: true,
            Records: records,
            NextWatermark: nextWatermark,
            HttpStatusCode: 200,
            Message: $"Read SnowSLM technical health for {records.Count} customer{(records.Count == 1 ? "" : "s")}.");
    }

    private async Task<ConnectorPollResult> PollCustomersDatasetAsync(
        ConnectorConnectionContext ctx,
        string? token,
        SnowSlmConnectionSettings settings,
        ConnectorPollRequest request,
        CancellationToken ct)
    {
        var selectedFields = ConnectorDatasetCatalog.ResolveSelectedFields(PlatformType, request.DatasetKey, request.SelectedFields);
        var pageSize = Math.Clamp(request.PageSize, 1, 1000);
        var maxPages = Math.Clamp(request.MaxPages, 1, 100);

        var query = $"$top={pageSize}";
        if (!string.IsNullOrWhiteSpace(request.Watermark))
        {
            query += $"&updatedSince={Uri.EscapeDataString(request.Watermark.Trim())}";
        }

        var currentUrl = BuildSlmUrl(ctx.BaseUrl, settings.CustomersPath, query, settings.UseFormatQuery);
        var records = new List<ConnectorPolledRecord>();
        DateTimeOffset? maxUpdated = TryParseSlmDate(request.Watermark);
        string? nextWatermark = maxUpdated?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? request.Watermark;
        int? lastStatusCode = null;

        for (var page = 0; page < maxPages && !string.IsNullOrWhiteSpace(currentUrl); page++)
        {
            var res = await SendSlmGetAsync(ctx, token, currentUrl, ct);
            if (res.BlockedBySsrf)
            {
                return new ConnectorPollResult(false, records, nextWatermark, null, res.ErrorMessage, BlockedBySsrf: true);
            }
            if (!res.Succeeded)
            {
                return new ConnectorPollResult(false, records, nextWatermark, res.StatusCode == 0 ? null : res.StatusCode, res.ErrorMessage);
            }

            lastStatusCode = res.StatusCode;
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(res.Body) ? "{}" : res.Body);
            var items = ExtractItems(doc.RootElement);
            foreach (var item in items)
            {
                var extId = TryGetJsonPropertyString(item, "customerId", "cid", "id", "serverName", "customerName", "name");
                if (string.IsNullOrWhiteSpace(extId)) continue;

                var updatedAt = TryParseSlmDate(TryGetJsonPropertyString(item, "updatedAt", "updated_at", "UpdatedDate", "modified"));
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

    private async Task<ConnectorPollResult> PollLegacyDatasetAsync(
        ConnectorConnectionContext ctx,
        string? token,
        SnowSlmConnectionSettings settings,
        ConnectorPollRequest request,
        string normalizedKey,
        CancellationToken ct)
    {
        var selectedFields = ConnectorDatasetCatalog.ResolveSelectedFields(PlatformType, request.DatasetKey, request.SelectedFields);
        var pageSize = Math.Clamp(request.PageSize, 1, 1000);
        var maxPages = Math.Clamp(request.MaxPages, 1, 100);

        var path = normalizedKey switch
        {
            SnowSlmDatasets.HealthMetrics => "/api/health-metrics",
            _ => $"/api/{Uri.EscapeDataString(normalizedKey)}"
        };
        var query = $"$top={pageSize}";
        if (!string.IsNullOrWhiteSpace(request.Watermark))
        {
            query += $"&updatedSince={Uri.EscapeDataString(request.Watermark.Trim())}";
        }

        var currentUrl = BuildSlmUrl(ctx.BaseUrl, path, query, settings.UseFormatQuery);
        var records = new List<ConnectorPolledRecord>();
        DateTimeOffset? maxUpdated = TryParseSlmDate(request.Watermark);
        string? nextWatermark = maxUpdated?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? request.Watermark;
        int? lastStatusCode = null;

        for (var page = 0; page < maxPages && !string.IsNullOrWhiteSpace(currentUrl); page++)
        {
            var res = await SendSlmGetAsync(ctx, token, currentUrl, ct);
            if (res.BlockedBySsrf)
            {
                return new ConnectorPollResult(false, records, nextWatermark, null, res.ErrorMessage, BlockedBySsrf: true);
            }
            if (!res.Succeeded)
            {
                return new ConnectorPollResult(false, records, nextWatermark, res.StatusCode == 0 ? null : res.StatusCode, res.ErrorMessage);
            }

            lastStatusCode = res.StatusCode;
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(res.Body) ? "{}" : res.Body);
            var items = ExtractItems(doc.RootElement);
            foreach (var item in items)
            {
                var extId = TryGetJsonPropertyString(item, "customerId", "cid", "id", "serverName", "customerName");
                if (string.IsNullOrWhiteSpace(extId)) continue;

                var updatedAt = TryParseSlmDate(TryGetJsonPropertyString(item, "updatedAt", "updated_at"));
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

    // ------------------------------------------------------------ snapshot builder

    private async Task<SlmSnapshotData> BuildCustomerSnapshotAsync(
        ConnectorConnectionContext ctx,
        string? token,
        SnowSlmConnectionSettings settings,
        SlmCustomerInfo customer,
        int pageSizeOverride,
        int maxPagesOverride,
        bool includeLicencesDetail,
        int? preloadedUsersCount,
        int? preloadedAppsCount,
        int? preloadedLicencesCount,
        IReadOnlyList<ConnectorTestStep>? steps,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var windows = new[] { 7, 14, 30, settings.ReportingDays }.Distinct().OrderBy(d => d).ToArray();
        var seen = windows.ToDictionary(d => d, _ => 0);
        var agents = new Dictionary<string, int>(StringComparer.Ordinal);
        var agentSystems = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var osCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var licences = new List<SlmLicenceRow>();

        var activeTotal = 0;
        var inactiveCount = 0;
        var quarantinedCount = 0;
        var old90Count = 0;
        var agentsChecked = 0;
        var fetchedTotal = 0;
        int? metaReportedTotal = null;
        DateTimeOffset? newestScan = null;
        var inventoryFailed = false;
        var blockedBySsrf = false;

        // 1. Computers (privacy-safe: discard hostnames/usernames immediately)
        var compBasePath = SnowSlmConnectionSettings.FormatCustomerPath(settings.ComputersPath, customer.CustomerId);
        var pageSize = Math.Clamp(pageSizeOverride, 1, 500);
        var maxPages = Math.Clamp(maxPagesOverride, 1, 50);
        string? nextUrl = BuildSlmUrl(ctx.BaseUrl, compBasePath, $"$top={pageSize}&$skip=0&$inlinecount=allpages", settings.UseFormatQuery);

        for (var page = 0; page < maxPages && !string.IsNullOrWhiteSpace(nextUrl); page++)
        {
            var res = await SendSlmGetAsync(ctx, token, nextUrl, ct);
            if (res.BlockedBySsrf)
            {
                blockedBySsrf = true;
                inventoryFailed = true;
                errors["inventory"] = FormatStepError(0, false, true, "computers");
                break;
            }
            if (!res.Succeeded)
            {
                if (page == 0)
                {
                    inventoryFailed = true;
                    errors["inventory"] = FormatStepError(res.StatusCode, res.NotJson, false, "computers");
                }
                else
                {
                    errors["inventoryPartial"] = FormatStepError(res.StatusCode, res.NotJson, false, "additional computer pages");
                }
                break;
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(res.Body) ? "{}" : res.Body);
            var items = ExtractItems(doc.RootElement);
            var pageMetaTotal = ExtractTotalCountOrNull(doc.RootElement);
            if (pageMetaTotal.HasValue && (!metaReportedTotal.HasValue || pageMetaTotal.Value > metaReportedTotal.Value))
            {
                metaReportedTotal = pageMetaTotal.Value;
            }

            if (items.Count == 0) break;
            fetchedTotal += items.Count;

            foreach (var item in items)
            {
                var status = TryGetJsonPropertyString(item, "Status", "ComputerStatus", "DeviceStatus", "status") ?? string.Empty;
                var osRaw = TryGetJsonPropertyString(item, "OperatingSystem", "OS", "OsName", "operatingSystem");
                var agentVer = TryGetJsonPropertyString(item, "ClientVersion", "InventoryAgentVersion", "ScannerVersion", "AgentVersion", "clientVersion");
                var scanDate = TryParseSlmDate(TryGetJsonPropertyString(item, "LastScanDate", "MostRecentScan", "MostRecentScanDate", "ScanDate", "UpdatedDate", "lastScanDate"));

                if (status.Contains("quarantin", StringComparison.OrdinalIgnoreCase))
                {
                    quarantinedCount++;
                    continue;
                }

                if (IsInactiveStatus(status))
                {
                    inactiveCount++;
                    continue;
                }

                activeTotal++;

                if (scanDate.HasValue)
                {
                    if (!newestScan.HasValue || scanDate.Value > newestScan.Value)
                    {
                        newestScan = scanDate.Value;
                    }

                    foreach (var d in windows)
                    {
                        if (scanDate.Value >= now.AddDays(-d)) seen[d]++;
                    }

                    if (scanDate.Value < now.AddDays(-90)) old90Count++;
                }
                else
                {
                    old90Count++;
                }

                var osFamily = ClassifyOsFamily(osRaw);
                osCounts[osFamily] = osCounts.GetValueOrDefault(osFamily) + 1;

                var verKey = ExtractAgentVersionKey(agentVer, osRaw);
                if (verKey is not null)
                {
                    agentsChecked++;
                    agents[verKey] = agents.GetValueOrDefault(verKey) + 1;

                    if (!agentSystems.TryGetValue(osFamily, out var sysMap))
                    {
                        sysMap = new Dictionary<string, int>(StringComparer.Ordinal);
                        agentSystems[osFamily] = sysMap;
                    }
                    sysMap[verKey] = sysMap.GetValueOrDefault(verKey) + 1;
                }
            }

            var nextLink = ExtractNextLinkFromJson(doc.RootElement);
            if (!string.IsNullOrWhiteSpace(nextLink))
            {
                try
                {
                    nextUrl = ResolveNextPageUrl(ctx.BaseUrl, nextLink);
                }
                catch (ConnectorSsrfException)
                {
                    blockedBySsrf = true;
                    errors["inventory"] = FormatStepError(0, false, true, "computers pagination");
                    break;
                }
            }
            else if (items.Count < pageSize || (metaReportedTotal.HasValue && fetchedTotal >= metaReportedTotal.Value))
            {
                nextUrl = null;
            }
            else
            {
                nextUrl = BuildSlmUrl(ctx.BaseUrl, compBasePath, $"$top={pageSize}&$skip={fetchedTotal}&$inlinecount=allpages", settings.UseFormatQuery);
            }
        }

        var agentsSampled = metaReportedTotal.HasValue && metaReportedTotal.Value > fetchedTotal;
        var agentsNote = agentsSampled
            ? $"Read {fetchedTotal.ToString("N0", CultureInfo.InvariantCulture)} of {metaReportedTotal!.Value.ToString("N0", CultureInfo.InvariantCulture)} devices (capped at {maxPages} pages)."
            : null;

        // 2. Optional counts
        var usersCount = preloadedUsersCount;
        if (!usersCount.HasValue && !blockedBySsrf)
        {
            var uRes = await FetchCountAsync(ctx, token, settings.UsersPath, customer.CustomerId, settings.UseFormatQuery, ct);
            if (uRes.Count.HasValue) usersCount = uRes.Count;
            else if (uRes.Error is not null) errors["users"] = uRes.Error;
        }

        var appsCount = preloadedAppsCount;
        if (!appsCount.HasValue && !blockedBySsrf)
        {
            var aRes = await FetchCountAsync(ctx, token, settings.ApplicationsPath, customer.CustomerId, settings.UseFormatQuery, ct);
            if (aRes.Count.HasValue) appsCount = aRes.Count;
            else if (aRes.Error is not null) errors["applications"] = aRes.Error;
        }

        var licencesCount = preloadedLicencesCount;
        if (includeLicencesDetail && !blockedBySsrf)
        {
            var licPath = SnowSlmConnectionSettings.FormatCustomerPath(settings.LicensesPath, customer.CustomerId);
            string? licUrl = BuildSlmUrl(ctx.BaseUrl, licPath, $"$top={LicencePageSize}&$skip=0&$inlinecount=allpages", settings.UseFormatQuery);
            var licFetched = 0;

            for (var p = 0; p < MaxLicencePages && !string.IsNullOrWhiteSpace(licUrl); p++)
            {
                var lRes = await SendSlmGetAsync(ctx, token, licUrl, ct);
                if (!lRes.Succeeded)
                {
                    if (p == 0) errors["licences"] = FormatStepError(lRes.StatusCode, lRes.NotJson, lRes.BlockedBySsrf, "licences");
                    break;
                }

                using var lDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(lRes.Body) ? "{}" : lRes.Body);
                var items = ExtractItems(lDoc.RootElement);
                var metaCount = ExtractTotalCountOrNull(lDoc.RootElement);
                if (metaCount.HasValue && (!licencesCount.HasValue || metaCount.Value > licencesCount.Value))
                {
                    licencesCount = metaCount.Value;
                }

                if (items.Count == 0) break;
                licFetched += items.Count;

                foreach (var item in items)
                {
                    var refId = TryGetJsonPropertyString(item, "LicenseId", "Id", "id", "licenseId", "AgreementNumber", "ref");
                    var product = TryGetJsonPropertyString(item, "ApplicationName", "ProductName", "Name", "Sku", "product", "application");
                    var qty = TryGetJsonInt(item, "Quantity", "LicenseCount", "PurchasedQuantity", "quantity");
                    var start = TryParseSlmDate(TryGetJsonPropertyString(item, "PurchaseDate", "ValidFrom", "SubscriptionStart", "start"));
                    var end = TryParseSlmDate(TryGetJsonPropertyString(item, "ExpirationDate", "ValidTo", "EndDate", "SubscriptionEnd", "end"));
                    var vendor = TryGetJsonPropertyString(item, "Manufacturer", "Publisher", "Vendor", "vendor");

                    if (string.IsNullOrWhiteSpace(refId) && string.IsNullOrWhiteSpace(product)) continue;

                    licences.Add(new SlmLicenceRow(
                        Ref: refId ?? product!,
                        Product: product ?? refId!,
                        Quantity: qty,
                        Start: start?.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        End: end?.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        Vendor: vendor));
                }

                if (items.Count < LicencePageSize || (licencesCount.HasValue && licFetched >= licencesCount.Value))
                {
                    licUrl = null;
                }
                else
                {
                    licUrl = BuildSlmUrl(ctx.BaseUrl, licPath, $"$top={LicencePageSize}&$skip={licFetched}&$inlinecount=allpages", settings.UseFormatQuery);
                }
            }

            if (!licencesCount.HasValue && licences.Count > 0)
            {
                licencesCount = licences.Count;
            }
        }
        else if (!licencesCount.HasValue && !blockedBySsrf)
        {
            var lRes = await FetchCountAsync(ctx, token, settings.LicensesPath, customer.CustomerId, settings.UseFormatQuery, ct);
            if (lRes.Count.HasValue) licencesCount = lRes.Count;
            else if (lRes.Error is not null) errors["licences"] = lRes.Error;
        }

        return new SlmSnapshotData(
            CustomerId: customer.CustomerId,
            CustomerName: customer.CustomerName,
            CheckedAt: now,
            Total: activeTotal,
            Inactive: inactiveCount,
            Quarantined: quarantinedCount,
            ReportingDays: settings.ReportingDays,
            Reporting: seen.GetValueOrDefault(settings.ReportingDays),
            Seen: seen,
            Old90: old90Count,
            NewestScan: newestScan,
            AgentsChecked: agentsChecked,
            AgentsSampled: agentsSampled,
            AgentsNote: agentsNote,
            Agents: agents,
            AgentSystems: agentSystems,
            OsCounts: osCounts,
            UsersCount: usersCount,
            ApplicationsCount: appsCount,
            LicencesCount: licencesCount,
            Licences: includeLicencesDetail ? licences : null,
            Errors: errors,
            Steps: steps,
            InventoryFailed: inventoryFailed,
            BlockedBySsrf: blockedBySsrf);
    }

    private static ConnectorTestPreview BuildPreview(
        SlmSnapshotData snap,
        SlmCustomerInfo target,
        IReadOnlyList<SlmCustomerInfo> customers,
        int reportingDays)
    {
        static string Num(int? n) => n is int v ? v.ToString("N0", CultureInfo.InvariantCulture) : "not read";
        static string When(DateTimeOffset? d) => d.HasValue
            ? d.Value.UtcDateTime.ToString("d MMM yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture)
            : "unknown";

        var label = string.IsNullOrWhiteSpace(target.CustomerName) || string.Equals(target.CustomerName, target.CustomerId, StringComparison.OrdinalIgnoreCase)
            ? $"CID {target.CustomerId}"
            : $"{target.CustomerName} (CID {target.CustomerId})";

        var figures = new List<ConnectorPreviewFigure>
        {
            new("Target customer", label),
            new("Active devices", Num(snap.Total)),
            new($"Scanned in the last {reportingDays} days", Num(snap.Reporting)),
            new("Scanned in the last 30 days", Num(snap.Seen.GetValueOrDefault(30))),
            new("Not seen for 90+ days", Num(snap.Old90)),
            new("Quarantined devices", Num(snap.Quarantined)),
            new("Newest scan", When(snap.NewestScan)),
            new("Agent versions read from", $"{Num(snap.AgentsChecked)} devices"),
            new("Users", Num(snap.UsersCount)),
            new("Applications", Num(snap.ApplicationsCount)),
            new("Licences", Num(snap.LicencesCount)),
        };

        var tables = new List<ConnectorPreviewTable>
        {
            new(
                "Customers",
                ["CID", "Name"],
                customers.Take(MaxPreviewRows)
                    .Select(c => (IReadOnlyList<string>)[c.CustomerId, string.IsNullOrWhiteSpace(c.CustomerName) ? "Unnamed" : c.CustomerName])
                    .ToList()),
            new(
                "Agent versions",
                ["Version", "Devices"],
                snap.Agents
                    .OrderByDescending(kv => kv.Value)
                    .Take(MaxPreviewRows)
                    .Select(kv => (IReadOnlyList<string>)[kv.Key, Num(kv.Value)])
                    .ToList()),
            new(
                "Operating systems",
                ["OS family", "Devices"],
                snap.OsCounts
                    .OrderByDescending(kv => kv.Value)
                    .Take(MaxPreviewRows)
                    .Select(kv => (IReadOnlyList<string>)[kv.Key, Num(kv.Value)])
                    .ToList()),
        };

        if (snap.Licences is { Count: > 0 })
        {
            tables.Add(new ConnectorPreviewTable(
                "Licences",
                ["Product", "Quantity", "Valid to"],
                snap.Licences
                    .Take(MaxPreviewRows)
                    .Select(l => (IReadOnlyList<string>)[l.Product, l.Quantity?.ToString("N0", CultureInfo.InvariantCulture) ?? "–", l.End ?? "–"])
                    .ToList()));
        }

        var problems = snap.Errors.Select(kv => $"{kv.Key}: {kv.Value}").ToList();
        if (!string.IsNullOrWhiteSpace(snap.AgentsNote))
        {
            problems.Add(snap.AgentsNote);
        }

        return new ConnectorTestPreview(figures, tables, problems);
    }

    // ------------------------------------------------------------ step probes

    private async Task<int?> ProbeCountStepAsync(
        ConnectorConnectionContext ctx,
        string? token,
        string pathTemplate,
        string cid,
        bool useFormatQuery,
        List<ConnectorTestStep> steps,
        string stepName,
        string permission,
        string singular,
        string plural,
        CancellationToken ct)
    {
        var path = SnowSlmConnectionSettings.FormatCustomerPath(pathTemplate, cid);
        var url = BuildSlmUrl(ctx.BaseUrl, path, "$top=1&$inlinecount=allpages", useFormatQuery);
        var res = await SendSlmGetAsync(ctx, token, url, ct);
        if (!res.Succeeded)
        {
            steps.Add(new ConnectorTestStep(
                stepName,
                permission,
                false,
                "bad",
                FormatStepError(res.StatusCode, res.NotJson, res.BlockedBySsrf, plural)));
            return null;
        }

        using var doc = JsonDocument.Parse(res.Body);
        var items = ExtractItems(doc.RootElement);
        var count = ExtractTotalCount(doc.RootElement, items.Count);
        steps.Add(new ConnectorTestStep(
            stepName,
            permission,
            false,
            count == 0 ? "skip" : "ok",
            count == 0 ? $"None found" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} {(count == 1 ? singular : plural)}"));
        return count;
    }

    private async Task<(int? Count, string? Error)> FetchCountAsync(
        ConnectorConnectionContext ctx,
        string? token,
        string pathTemplate,
        string cid,
        bool useFormatQuery,
        CancellationToken ct)
    {
        var path = SnowSlmConnectionSettings.FormatCustomerPath(pathTemplate, cid);
        var url = BuildSlmUrl(ctx.BaseUrl, path, "$top=1&$inlinecount=allpages", useFormatQuery);
        var res = await SendSlmGetAsync(ctx, token, url, ct);
        if (!res.Succeeded)
        {
            return (null, FormatStepError(res.StatusCode, res.NotJson, res.BlockedBySsrf, "count"));
        }

        using var doc = JsonDocument.Parse(res.Body);
        var items = ExtractItems(doc.RootElement);
        return (ExtractTotalCount(doc.RootElement, items.Count), null);
    }

    // ------------------------------------------------------------ HTTP with 429 retry + JSON check

    private sealed record SlmHttpResult(
        bool Succeeded,
        int StatusCode,
        string Body,
        bool NotJson,
        bool BlockedBySsrf,
        string? ErrorMessage);

    private async Task<SlmHttpResult> SendSlmGetAsync(
        ConnectorConnectionContext ctx,
        string? token,
        string url,
        CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var (ok, statusCode, body, headers, ssrf, err) = await SendValidatedAsync(ctx, HttpMethod.Get, url, token, null, ct);

            if (ssrf is not null)
            {
                return new SlmHttpResult(false, 0, string.Empty, false, true, ScrubForContext(ssrf.Message, ctx.Credentials));
            }

            if (statusCode == 429 && attempt < 2)
            {
                var delaySeconds = 5;
                if (headers?.RetryAfter?.Delta is { } delta)
                {
                    delaySeconds = Math.Clamp((int)Math.Ceiling(delta.TotalSeconds), 1, 60);
                }
                else if (headers?.RetryAfter?.Date is { } retryDate)
                {
                    var secs = (int)Math.Ceiling((retryDate - DateTimeOffset.UtcNow).TotalSeconds);
                    if (secs > 60)
                    {
                        return new SlmHttpResult(false, statusCode, body, false, false, err);
                    }
                    delaySeconds = Math.Max(1, secs);
                }

                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                continue;
            }

            if (!ok)
            {
                return new SlmHttpResult(false, statusCode, body, false, false, err);
            }

            if (!IsJsonPayload(body))
            {
                return new SlmHttpResult(false, statusCode, body, true, false,
                    "The server answered, but not with JSON. Check the SLM Web API address and that $format=json is enabled.");
            }

            if (SpacingMs > 0)
            {
                await Task.Delay(SpacingMs, ct);
            }

            return new SlmHttpResult(true, statusCode, body, false, false, null);
        }
    }

    private static bool IsJsonPayload(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string BuildSlmUrl(string baseUrl, string path, string query, bool useFormatQuery)
    {
        var qs = useFormatQuery
            ? (string.IsNullOrEmpty(query) ? "$format=json" : $"{query}&$format=json")
            : query;
        var relative = string.IsNullOrEmpty(qs) ? path : $"{path}?{qs}";
        return CombineUrl(baseUrl, relative);
    }

    // ------------------------------------------------------------ SLM 9 JSON parsing helpers

    internal static List<JsonElement> ExtractItems(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root.EnumerateArray().Select(e => e.Clone()).ToList();
        }

        if (root.ValueKind != JsonValueKind.Object) return [];

        string[] envelopeKeys = ["Body", "items", "customers", "value", "data", "results"];
        foreach (var key in envelopeKeys)
        {
            if (TryGetPropertyIgnoreCase(root, key, out var propVal))
            {
                if (propVal.ValueKind == JsonValueKind.Array)
                {
                    return propVal.EnumerateArray().Select(e => e.Clone()).ToList();
                }

                if (propVal.ValueKind == JsonValueKind.Object)
                {
                    return [propVal.Clone()];
                }
            }
        }

        return [];
    }

    internal static int ExtractTotalCount(JsonElement root, int fallbackCount)
        => ExtractTotalCountOrNull(root) ?? fallbackCount;

    internal static int? ExtractTotalCountOrNull(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;

        if (TryGetPropertyIgnoreCase(root, "Meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            var metaCount = TryGetJsonInt(meta, "Count", "TotalCount", "total", "totalItems");
            if (metaCount.HasValue) return metaCount.Value;
        }

        return TryGetJsonInt(root, "@odata.count", "odata.count", "totalCount", "total_items", "count");
    }

    internal static DateTimeOffset? TryParseSlmDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();

        var msMatch = MsJsonDateRegex().Match(trimmed);
        if (msMatch.Success && long.TryParse(msMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var millis))
        {
            try
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(millis);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        return TryParseDateTimeOffset(trimmed);
    }

    private static List<SlmCustomerInfo> ExtractCustomers(JsonElement root)
    {
        var items = ExtractItems(root);
        var result = new List<SlmCustomerInfo>(items.Count);
        foreach (var item in items)
        {
            var cid = TryGetJsonPropertyString(item, "CustomerId", "CID", "customerId", "cid", "Id", "id");
            if (string.IsNullOrWhiteSpace(cid)) continue;

            var name = TryGetJsonPropertyString(item, "Name", "CustomerName", "customerName", "name") ?? cid;
            var site = TryGetJsonPropertyString(item, "SiteName", "siteName", "Site");
            result.Add(new SlmCustomerInfo(cid.Trim(), name.Trim(), site?.Trim()));
        }
        return result;
    }

    private static SlmCustomerInfo ResolveTargetCustomer(string? explicitCid, IReadOnlyList<SlmCustomerInfo> customers)
    {
        if (explicitCid is not null)
        {
            var match = customers.FirstOrDefault(c => string.Equals(c.CustomerId, explicitCid, StringComparison.OrdinalIgnoreCase));
            return match ?? new SlmCustomerInfo(explicitCid, explicitCid, null);
        }

        return customers.Count > 0
            ? customers[0]
            : new SlmCustomerInfo("1", "Default customer", null);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static int? TryGetJsonInt(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var val)) continue;
            if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var i)) return i;
            if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        return null;
    }

    private static bool IsInactiveStatus(string status)
        => status.Equals("inactive", StringComparison.OrdinalIgnoreCase)
           || status.Equals("deleted", StringComparison.OrdinalIgnoreCase)
           || status.Equals("archived", StringComparison.OrdinalIgnoreCase)
           || status.Equals("retired", StringComparison.OrdinalIgnoreCase)
           || status.Equals("decommissioned", StringComparison.OrdinalIgnoreCase);

    internal static string ClassifyOsFamily(string? os)
    {
        if (string.IsNullOrWhiteSpace(os)) return "Unknown";
        if (os.Contains("windows", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (os.Contains("mac", StringComparison.OrdinalIgnoreCase) || os.Contains("os x", StringComparison.OrdinalIgnoreCase) || os.Contains("darwin", StringComparison.OrdinalIgnoreCase)) return "macOS";
        if (UnixOsRegex().IsMatch(os)) return "Unix";
        if (os.Contains("linux", StringComparison.OrdinalIgnoreCase) || os.Contains("ubuntu", StringComparison.OrdinalIgnoreCase) || os.Contains("red hat", StringComparison.OrdinalIgnoreCase) || os.Contains("centos", StringComparison.OrdinalIgnoreCase) || os.Contains("debian", StringComparison.OrdinalIgnoreCase) || os.Contains("suse", StringComparison.OrdinalIgnoreCase)) return "Linux";
        return "Other";
    }

    internal static string? ExtractAgentVersionKey(string? version, string? os)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var m = AgentMajorMinorRegex().Match(version);
        if (!m.Success) return null;
        var prefix = !string.IsNullOrWhiteSpace(os) && UnixOsRegex().IsMatch(os) ? "unix " : string.Empty;
        return $"{prefix}{m.Groups[1].Value}.{m.Groups[2].Value}";
    }

    /// <summary>Friendly error wording that never leaks the server URL, credentials or raw HTTP reply.</summary>
    public static string FormatStepError(int statusCode, bool isNotJson, bool isSsrf, string context)
    {
        if (isSsrf)
            return "Blocked by outbound URL policy. Private or on-premises hosts must be listed in CONNECTOR_ALLOWED_PRIVATE_HOSTS.";
        if (isNotJson)
            return "The server answered, but not with JSON. Check the SLM Web API address and that $format=json is enabled.";
        if (statusCode is 401 or 403)
            return "Sign-in rejected or insufficient rights. Confirm the SLM account has the API Users role.";
        if (statusCode == 404)
            return $"Not found on this SLM server when reading {context} (check the Customer ID or API path for your SLM version).";
        if (statusCode == 429)
            return "SLM asked Sync to slow down (HTTP 429); it will retry on the next run.";
        if (statusCode > 0)
            return $"The SLM server answered HTTP {statusCode} while reading {context}.";
        return $"Couldn't reach the SLM server while reading {context}.";
    }

    public static string Summarise(IReadOnlyList<ConnectorTestStep> steps)
    {
        var bad = steps.Where(s => s.State == "bad").ToList();
        if (bad.Count == 0) return "Everything the SLM health reading needs is there.";
        var first = $"{bad[0].Name}: {bad[0].Text}";
        return steps.Any(s => s.Required && s.State != "ok")
            ? $"This connection can't be used yet. {first}"
            : $"It connects, but something optional couldn't be read. {first}";
    }

    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record SlmCustomerInfo(string CustomerId, string CustomerName, string? SiteName);
    private sealed record SlmLicenceRow(string Ref, string Product, int? Quantity, string? Start, string? End, string? Vendor);

    private sealed record SlmSnapshotData(
        string CustomerId,
        string CustomerName,
        DateTimeOffset CheckedAt,
        int Total,
        int Inactive,
        int Quarantined,
        int ReportingDays,
        int Reporting,
        Dictionary<int, int> Seen,
        int Old90,
        DateTimeOffset? NewestScan,
        int AgentsChecked,
        bool AgentsSampled,
        string? AgentsNote,
        Dictionary<string, int> Agents,
        Dictionary<string, Dictionary<string, int>> AgentSystems,
        Dictionary<string, int> OsCounts,
        int? UsersCount,
        int? ApplicationsCount,
        int? LicencesCount,
        List<SlmLicenceRow>? Licences,
        Dictionary<string, string> Errors,
        IReadOnlyList<ConnectorTestStep>? Steps,
        bool InventoryFailed,
        bool BlockedBySsrf)
    {
        public string ToJsonString()
        {
            var obj = new JsonObject
            {
                ["customerId"] = CustomerId,
                ["customerName"] = CustomerName,
                ["platform"] = "Snow License Manager",
                ["checkedAt"] = CheckedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["total"] = Total,
                ["inactive"] = Inactive,
                ["quarantined"] = Quarantined,
                ["reportingDays"] = ReportingDays,
                ["reporting"] = Reporting,
                ["old90"] = Old90,
                ["newestScan"] = NewestScan?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["agentsChecked"] = AgentsChecked,
                ["agentsSampled"] = AgentsSampled,
                ["agentsNote"] = AgentsNote,
                ["usersCount"] = UsersCount,
                ["applicationsCount"] = ApplicationsCount,
                ["licencesCount"] = LicencesCount,
            };

            var seenObj = new JsonObject();
            foreach (var (d, count) in Seen.OrderBy(kv => kv.Key))
            {
                seenObj[d.ToString(CultureInfo.InvariantCulture)] = count;
            }
            obj["seen"] = seenObj;

            var agentsObj = new JsonObject();
            foreach (var (ver, count) in Agents.OrderByDescending(kv => kv.Value))
            {
                agentsObj[ver] = count;
            }
            obj["agents"] = agentsObj;

            var sysObj = new JsonObject();
            foreach (var (os, map) in AgentSystems)
            {
                var inner = new JsonObject();
                foreach (var (ver, count) in map.OrderByDescending(kv => kv.Value))
                {
                    inner[ver] = count;
                }
                sysObj[os] = inner;
            }
            obj["agentSystems"] = sysObj;

            var osObj = new JsonObject();
            foreach (var (os, count) in OsCounts.OrderByDescending(kv => kv.Value))
            {
                osObj[os] = count;
            }
            obj["osCounts"] = osObj;

            var errObj = new JsonObject();
            foreach (var (k, v) in Errors)
            {
                errObj[k] = v;
            }
            obj["errors"] = errObj;

            if (Licences is not null)
            {
                var licArr = new JsonArray();
                foreach (var l in Licences)
                {
                    licArr.Add(new JsonObject
                    {
                        ["ref"] = l.Ref,
                        ["product"] = l.Product,
                        ["quantity"] = l.Quantity,
                        ["start"] = l.Start,
                        ["end"] = l.End,
                        ["vendor"] = l.Vendor,
                    });
                }
                obj["licences"] = licArr;
            }

            if (Steps is not null)
            {
                var stepArr = new JsonArray();
                foreach (var s in Steps)
                {
                    stepArr.Add(new JsonObject
                    {
                        ["name"] = s.Name,
                        ["perm"] = s.Permission,
                        ["must"] = s.Required,
                        ["state"] = s.State,
                        ["text"] = s.Text,
                    });
                }
                obj["steps"] = stepArr;
            }

            return obj.ToJsonString();
        }
    }

    [GeneratedRegex(@"^/Date\((-?\d+)(?:[+-]\d{4})?\)/$")]
    private static partial Regex MsJsonDateRegex();

    [GeneratedRegex(@"\b(aix|solaris|hp-?ux|unix)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UnixOsRegex();

    [GeneratedRegex(@"^\s*(\d+)\.(\d+)")]
    private static partial Regex AgentMajorMinorRegex();
}
