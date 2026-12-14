using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Orbit.Api.Data;

/// <summary>
/// PostgreSQL-backed ORBIT read model: reads persisted snapshots from orbit.read_snapshots
/// and overlays live shared.accounts, shared.account_identifiers, orbit.account_settings,
/// and orbit.engagement_snapshots so ORBIT and SAMSync share one live customer directory.
/// </summary>
public sealed class PostgresOrbitReadModel(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock) : IOrbitReadModel
{
    private const string NoQuery = "_";

    public string SourceName => "postgres";
    public DateTimeOffset CapturedAt { get; private set; } = clock.GetUtcNow();

    public JsonNode? Get(string route, IQueryCollection query)
        => GetAsync(route, query, CancellationToken.None).GetAwaiter().GetResult();

    public async Task<JsonNode?> GetAsync(string route, IQueryCollection query, CancellationToken ct = default)
    {
        var cleanRoute = route.Trim('/');
        var key = DemoReadModel.NormaliseQuery(string.Join('&', query
            .Where(q => q.Key != "k" && q.Key != "_")
            .Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value.ToString())}")));

        await using var scope = scopeFactory.CreateAsyncScope();
        var orbit = scope.ServiceProvider.GetRequiredService<OrbitDbContext>();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        var matches = await orbit.ReadSnapshots.AsNoTracking()
            .Where(r => r.Route == cleanRoute && (r.QueryKey == key || r.QueryKey == NoQuery))
            .ToListAsync(ct);

        var row = matches.FirstOrDefault(r => r.QueryKey == key)
               ?? matches.FirstOrDefault(r => r.QueryKey == NoQuery);
        if (row is null)
        {
            return null;
        }

        CapturedAt = row.CapturedAt;
        var node = JsonNode.Parse(row.PayloadJson);
        if (node is null)
        {
            return null;
        }

        DemoReadModel.ShiftDates(node, clock.GetUtcNow() - row.CapturedAt);

        if (cleanRoute.Equals("state", StringComparison.OrdinalIgnoreCase) ||
            cleanRoute.Equals("engagement", StringComparison.OrdinalIgnoreCase) ||
            cleanRoute.Equals("tech", StringComparison.OrdinalIgnoreCase))
        {
            await ApplySharedAccountsOverlayAsync(cleanRoute, node, orbit, platform, ct);
        }

        return node;
    }

    private async Task ApplySharedAccountsOverlayAsync(
        string route,
        JsonNode node,
        OrbitDbContext orbit,
        PlatformDbContext platform,
        CancellationToken ct)
    {
        var accounts = await platform.Accounts.AsNoTracking().ToListAsync(ct);
        var identifiers = await platform.AccountIdentifiers.AsNoTracking()
            .Where(i => i.ArchivedAt == null && i.AccountId != null &&
                        (i.IdentifierType == "orbit_legacy_key" ||
                         i.IdentifierType == "snow_atlas_slug" ||
                         i.IdentifierType == "snow_slm_customer_name"))
            .ToListAsync(ct);
        var settings = await platform.OrbitAccountSettings.AsNoTracking().ToListAsync(ct);
        var snapshots = await orbit.EngagementSnapshots.AsNoTracking()
            .OrderByDescending(s => s.SnapshotDate)
            .ToListAsync(ct);

        IReadOnlyList<OrbitPlatformCheck> checks = [];
        IReadOnlyList<OrbitSignal> openSignals = [];
        IReadOnlyList<OrbitAccountMetricDaily> metrics = [];
        IReadOnlyList<SharedPlatformConnection> connections = [];

        if (route.Equals("state", StringComparison.OrdinalIgnoreCase) ||
            route.Equals("tech", StringComparison.OrdinalIgnoreCase))
        {
            checks = await platform.OrbitPlatformChecks.AsNoTracking()
                .OrderByDescending(c => c.CheckedAt)
                .ToListAsync(ct);
            openSignals = await platform.OrbitSignals.AsNoTracking()
                .Where(s => s.ResolvedAt == null && s.Status != "Resolved")
                .OrderByDescending(s => s.DetectedAt)
                .ToListAsync(ct);
            metrics = await platform.OrbitAccountMetricsDaily.AsNoTracking()
                .OrderByDescending(m => m.MetricDate)
                .ToListAsync(ct);
            connections = await platform.PlatformConnections.AsNoTracking()
                .Where(c => c.ArchivedAt == null)
                .ToListAsync(ct);
        }

        var accountById = accounts.ToDictionary(a => a.Id);
        var accountByLegacyKey = new Dictionary<string, SharedAccount>(StringComparer.OrdinalIgnoreCase);
        var accountBySlug = new Dictionary<string, SharedAccount>(StringComparer.OrdinalIgnoreCase);
        var accountByName = new Dictionary<string, SharedAccount>(StringComparer.OrdinalIgnoreCase);

        foreach (var a in accounts)
        {
            accountByName.TryAdd(a.Name.Trim(), a);
        }

        foreach (var ident in identifiers)
        {
            if (ident.AccountId is not Guid aid || !accountById.TryGetValue(aid, out var acc))
            {
                continue;
            }

            if (string.Equals(ident.IdentifierType, "orbit_legacy_key", StringComparison.Ordinal))
            {
                accountByLegacyKey.TryAdd(ident.IdentifierValue, acc);
            }
            else if (string.Equals(ident.IdentifierType, "snow_atlas_slug", StringComparison.Ordinal))
            {
                accountBySlug.TryAdd(ident.IdentifierValue, acc);
            }
        }

        var settingByAccount = settings.ToDictionary(s => s.AccountId);
        var latestSnapByAccount = new Dictionary<Guid, OrbitEngagementSnapshot>();
        foreach (var snap in snapshots)
        {
            latestSnapByAccount.TryAdd(snap.AccountId, snap);
        }

        var now = clock.GetUtcNow();

        if (route.Equals("state", StringComparison.OrdinalIgnoreCase) && node is JsonObject stateObj)
        {
            stateObj["demo"] = false;
            stateObj["setupComplete"] = true;

            if (stateObj["atlas"] is JsonObject atlasObj && atlasObj["tenants"] is JsonArray tenants)
            {
                var updatedTenants = new JsonArray();
                foreach (var t in tenants)
                {
                    if (t is not JsonObject tObj) continue;
                    var tid = (string?)tObj["id"] ?? string.Empty;
                    var tname = (string?)tObj["name"] ?? string.Empty;
                    var matched = ResolveAccount(null, tid, tname, accountByLegacyKey, accountBySlug, accountByName);
                    if (matched is not null)
                    {
                        if (matched.ArchivedAt is not null || !matched.IsActive) continue;
                        var cloned = (JsonObject)tObj.DeepClone();
                        cloned["name"] = matched.Name;
                        updatedTenants.Add(cloned);
                    }
                    else
                    {
                        updatedTenants.Add(tObj.DeepClone());
                    }
                }
                atlasObj["tenants"] = updatedTenants;
            }

            ApplyLiveTelemetryOverlay(route, stateObj, accounts, identifiers, checks, openSignals, metrics, connections, now);
            return;
        }

        if (route.Equals("engagement", StringComparison.OrdinalIgnoreCase) &&
            node is JsonObject engObj &&
            engObj["customers"] is JsonArray customersArr)
        {
            var seenAccountIds = new HashSet<Guid>();
            var updatedCustomers = new JsonArray();

            foreach (var c in customersArr)
            {
                if (c is not JsonObject cObj) continue;
                var cid = (string?)cObj["id"] ?? string.Empty;
                var kind = (string?)cObj["kind"] ?? "atlas";
                var siteName = (string?)cObj["siteName"];
                var cname = (string?)cObj["name"] ?? string.Empty;

                var legacyKey = string.Equals(kind, "atlas", StringComparison.OrdinalIgnoreCase)
                    ? $"atlas:{cid}"
                    : (!string.IsNullOrWhiteSpace(siteName) ? $"spe:{siteName}:{cname}" : null);

                var matched = ResolveAccount(legacyKey, cid, cname, accountByLegacyKey, accountBySlug, accountByName);
                if (matched is not null)
                {
                    seenAccountIds.Add(matched.Id);
                    if (matched.ArchivedAt is not null || !matched.IsActive)
                    {
                        continue;
                    }

                    var cloned = (JsonObject)cObj.DeepClone();
                    cloned["name"] = matched.Name;

                    if (latestSnapByAccount.TryGetValue(matched.Id, out var snap))
                    {
                        var score = (int)Math.Round(snap.EngagementScore);
                        cloned["score"] = score;
                        cloned["band"] = BandForScore(score);
                    }

                    if (settingByAccount.TryGetValue(matched.Id, out var st))
                    {
                        cloned["muted"] = st.MutedUntil.HasValue && st.MutedUntil.Value > now;
                    }

                    updatedCustomers.Add(cloned);
                }
                else
                {
                    updatedCustomers.Add(cObj.DeepClone());
                }
            }

            // Append additional active shared.accounts (e.g. accounts created in SAMSync)
            foreach (var acc in accounts.Where(a => a.ArchivedAt == null && a.IsActive && !seenAccountIds.Contains(a.Id))
                                         .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                var score = latestSnapByAccount.TryGetValue(acc.Id, out var snap)
                    ? (int)Math.Round(snap.EngagementScore)
                    : 50;
                var muted = settingByAccount.TryGetValue(acc.Id, out var st)
                    && st.MutedUntil.HasValue
                    && st.MutedUntil.Value > now;

                updatedCustomers.Add(new JsonObject
                {
                    ["id"] = acc.Id.ToString(),
                    ["name"] = acc.Name,
                    ["kind"] = "samsync",
                    ["siteName"] = null,
                    ["hosted"] = false,
                    ["score"] = score,
                    ["band"] = BandForScore(score),
                    ["trend"] = 0,
                    ["checkedAt"] = now.ToString("O"),
                    ["muted"] = muted,
                    ["capped"] = null,
                    ["partial"] = false,
                    ["parts"] = new JsonArray(),
                    ["actions"] = new JsonArray(),
                    ["hist"] = new JsonArray()
                });
            }

            engObj["customers"] = updatedCustomers;
            return;
        }

        if (route.Equals("tech", StringComparison.OrdinalIgnoreCase) &&
            node is JsonObject techObj &&
            techObj["scores"] is JsonObject scoresObj)
        {
            foreach (var key in scoresObj.Select(p => p.Key).ToList())
            {
                if (accountByLegacyKey.TryGetValue(key, out var matched) &&
                    (matched.ArchivedAt is not null || !matched.IsActive))
                {
                    scoresObj.Remove(key);
                }
            }

            ApplyLiveTelemetryOverlay(route, techObj, accounts, identifiers, checks, openSignals, metrics, connections, now);
        }
    }

    internal static void ApplyLiveTelemetryOverlay(
        string route,
        JsonObject rootObj,
        IReadOnlyList<SharedAccount> accounts,
        IReadOnlyList<SharedAccountIdentifier> identifiers,
        IReadOnlyList<OrbitPlatformCheck> checks,
        IReadOnlyList<OrbitSignal> openSignals,
        IReadOnlyList<OrbitAccountMetricDaily> metrics,
        IReadOnlyList<SharedPlatformConnection> connections,
        DateTimeOffset now)
    {
        var accountById = accounts.ToDictionary(a => a.Id);
        var accountByLegacyKey = new Dictionary<string, SharedAccount>(StringComparer.OrdinalIgnoreCase);
        var accountBySlug = new Dictionary<string, SharedAccount>(StringComparer.OrdinalIgnoreCase);
        var accountByName = new Dictionary<string, SharedAccount>(StringComparer.OrdinalIgnoreCase);
        var legacyKeyByAccountId = new Dictionary<Guid, string>();
        var slugByAccountId = new Dictionary<Guid, string>();

        foreach (var a in accounts)
        {
            accountByName.TryAdd(a.Name.Trim(), a);
        }

        foreach (var ident in identifiers)
        {
            if (ident.AccountId is not Guid aid || !accountById.TryGetValue(aid, out var acc))
            {
                continue;
            }

            if (string.Equals(ident.IdentifierType, "orbit_legacy_key", StringComparison.Ordinal))
            {
                accountByLegacyKey.TryAdd(ident.IdentifierValue, acc);
                legacyKeyByAccountId.TryAdd(aid, ident.IdentifierValue);
            }
            else if (string.Equals(ident.IdentifierType, "snow_atlas_slug", StringComparison.Ordinal))
            {
                accountBySlug.TryAdd(ident.IdentifierValue, acc);
                slugByAccountId.TryAdd(aid, ident.IdentifierValue);
            }
        }

        var checksByAccount = checks
            .OrderByDescending(c => c.CheckedAt)
            .GroupBy(c => c.AccountId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var signalsByAccount = openSignals
            .Where(s => s.ResolvedAt == null && !string.Equals(s.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.DetectedAt)
            .GroupBy(s => s.AccountId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var metricsByAccount = metrics
            .OrderByDescending(m => m.MetricDate)
            .GroupBy(m => m.AccountId)
            .ToDictionary(g => g.Key, g => g.ToList());

        if (route.Equals("state", StringComparison.OrdinalIgnoreCase))
        {
            OverlayState(rootObj, accountById, accountByLegacyKey, accountBySlug, accountByName, slugByAccountId, checks, checksByAccount, openSignals, metricsByAccount, connections);
            return;
        }

        if (route.Equals("tech", StringComparison.OrdinalIgnoreCase))
        {
            OverlayTech(rootObj, accountById, legacyKeyByAccountId, slugByAccountId, checksByAccount, signalsByAccount, metricsByAccount);
        }
    }

    private static void OverlayState(
        JsonObject stateObj,
        IReadOnlyDictionary<Guid, SharedAccount> accountById,
        IReadOnlyDictionary<string, SharedAccount> accountByLegacyKey,
        IReadOnlyDictionary<string, SharedAccount> accountBySlug,
        IReadOnlyDictionary<string, SharedAccount> accountByName,
        IReadOnlyDictionary<Guid, string> slugByAccountId,
        IReadOnlyList<OrbitPlatformCheck> checks,
        IReadOnlyDictionary<Guid, List<OrbitPlatformCheck>> checksByAccount,
        IReadOnlyList<OrbitSignal> openSignals,
        IReadOnlyDictionary<Guid, List<OrbitAccountMetricDaily>> metricsByAccount,
        IReadOnlyList<SharedPlatformConnection> connections)
    {
        var snConnections = connections
            .Where(c => c.ArchivedAt == null && string.Equals(c.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (snConnections.Count > 0)
        {
            var snConn = snConnections.FirstOrDefault(c => c.IsEnabled) ?? snConnections[0];
            var snObj = stateObj["sn"] as JsonObject ?? new JsonObject();
            snObj["status"] = snConn.IsEnabled ? "connected" : "disconnected";
            snObj["instance"] = snConn.BaseUrl ?? string.Empty;
            snObj["error"] = snConn.LastError;
            stateObj["sn"] = snObj;
        }

        if (checks.Count == 0 && openSignals.Count == 0 && metricsByAccount.Count == 0)
        {
            return;
        }

        if (checks.Count > 0)
        {
            stateObj["lastPoll"] = checks.Max(c => c.CheckedAt).ToString("O");
        }

        // Overlay SnowAtlas tenants
        if (stateObj["atlas"] is JsonObject atlasObj)
        {
            var tenants = atlasObj["tenants"] as JsonArray ?? new JsonArray();
            var overlaidAccountIds = new HashSet<Guid>();

            foreach (var item in tenants)
            {
                if (item is not JsonObject tObj) continue;
                var tid = (string?)tObj["id"] ?? string.Empty;
                var tname = (string?)tObj["name"] ?? string.Empty;
                var matched = ResolveAccount(null, tid, tname, accountByLegacyKey, accountBySlug, accountByName);
                if (matched is null) continue;

                var atlasCheck = checksByAccount.GetValueOrDefault(matched.Id)?
                    .FirstOrDefault(c => string.Equals(c.SourcePlatform, "SnowAtlas", StringComparison.OrdinalIgnoreCase));
                var atlasMetric = metricsByAccount.GetValueOrDefault(matched.Id)?
                    .FirstOrDefault(m => string.Equals(m.SourcePlatform, "SnowAtlas", StringComparison.OrdinalIgnoreCase));

                if (atlasCheck is null && atlasMetric is null) continue;

                overlaidAccountIds.Add(matched.Id);
                if (atlasMetric is not null)
                {
                    tObj["total"] = atlasMetric.TotalDeviceCount;
                    tObj["recent"] = atlasMetric.ActiveDeviceCount;
                    tObj["stale"] = atlasMetric.StaleDeviceCount;
                }
                if (atlasCheck is not null)
                {
                    tObj["checkedAt"] = atlasCheck.CheckedAt.ToString("O");
                    tObj["status"] = MapCheckStatus(atlasCheck.Status);
                    tObj["stale"] = atlasMetric?.StaleDeviceCount ?? atlasCheck.StaleDeviceCount;
                    tObj["error"] = string.Equals(atlasCheck.Status, "Healthy", StringComparison.OrdinalIgnoreCase)
                        ? null
                        : atlasCheck.Status;
                }
            }

            foreach (var (accId, acc) in accountById.Where(kv => kv.Value.ArchivedAt == null && kv.Value.IsActive && !overlaidAccountIds.Contains(kv.Key)))
            {
                var atlasCheck = checksByAccount.GetValueOrDefault(accId)?
                    .FirstOrDefault(c => string.Equals(c.SourcePlatform, "SnowAtlas", StringComparison.OrdinalIgnoreCase));
                var atlasMetric = metricsByAccount.GetValueOrDefault(accId)?
                    .FirstOrDefault(m => string.Equals(m.SourcePlatform, "SnowAtlas", StringComparison.OrdinalIgnoreCase));

                if (atlasCheck is null && atlasMetric is null) continue;

                var slug = slugByAccountId.TryGetValue(accId, out var s) ? s : accId.ToString("N")[..12];
                tenants.Add(new JsonObject
                {
                    ["id"] = slug,
                    ["name"] = acc.Name,
                    ["host"] = "snowatlas.live",
                    ["ready"] = true,
                    ["status"] = atlasCheck is not null ? MapCheckStatus(atlasCheck.Status) : "ok",
                    ["checkedAt"] = (atlasCheck?.CheckedAt ?? DateTimeOffset.UtcNow).ToString("O"),
                    ["error"] = atlasCheck is not null && !string.Equals(atlasCheck.Status, "Healthy", StringComparison.OrdinalIgnoreCase) ? atlasCheck.Status : null,
                    ["total"] = atlasMetric?.TotalDeviceCount ?? 0,
                    ["recent"] = atlasMetric?.ActiveDeviceCount ?? 0,
                    ["stale"] = atlasMetric?.StaleDeviceCount ?? atlasCheck?.StaleDeviceCount ?? 0
                });
            }

            atlasObj["tenants"] = tenants;
        }

        // Overlay SnowSLM sites
        if (stateObj["snow"] is JsonObject snowObj && snowObj["sites"] is JsonArray sites)
        {
            foreach (var siteNode in sites)
            {
                if (siteNode is not JsonObject siteObj || siteObj["customers"] is not JsonArray custs) continue;
                var siteId = (string?)siteObj["id"] ?? string.Empty;
                var anyCustomerUpdated = false;
                DateTimeOffset? latestSiteCheck = null;
                var totalDevices = 0;
                var totalStale = 0;

                foreach (var custNode in custs)
                {
                    if (custNode is not JsonObject cObj) continue;
                    var cname = (string?)cObj["name"] ?? string.Empty;
                    var matched = ResolveAccount($"spe:{siteId}:{cname}", string.Empty, cname, accountByLegacyKey, accountBySlug, accountByName);
                    if (matched is not null)
                    {
                        var slmCheck = checksByAccount.GetValueOrDefault(matched.Id)?
                            .FirstOrDefault(c => string.Equals(c.SourcePlatform, "SnowSLM", StringComparison.OrdinalIgnoreCase));
                        var slmMetric = metricsByAccount.GetValueOrDefault(matched.Id)?
                            .FirstOrDefault(m => string.Equals(m.SourcePlatform, "SnowSLM", StringComparison.OrdinalIgnoreCase));

                        if (slmCheck is not null || slmMetric is not null)
                        {
                            anyCustomerUpdated = true;
                            if (slmMetric is not null)
                            {
                                cObj["total"] = slmMetric.TotalDeviceCount;
                                cObj["stale"] = slmMetric.StaleDeviceCount;
                            }
                            if (slmCheck is not null)
                            {
                                cObj["newest"] = slmCheck.CheckedAt.ToString("O");
                                cObj["stale"] = slmMetric?.StaleDeviceCount ?? slmCheck.StaleDeviceCount;
                                if (!latestSiteCheck.HasValue || slmCheck.CheckedAt > latestSiteCheck.Value)
                                {
                                    latestSiteCheck = slmCheck.CheckedAt;
                                }
                            }
                        }
                    }

                    totalDevices += cObj["total"]?.GetValue<int>() ?? 0;
                    totalStale += cObj["stale"]?.GetValue<int>() ?? 0;
                }

                if (anyCustomerUpdated)
                {
                    siteObj["total"] = totalDevices;
                    siteObj["stale"] = totalStale;
                    if (latestSiteCheck.HasValue)
                    {
                        siteObj["checkedAt"] = latestSiteCheck.Value.ToString("O");
                    }
                    siteObj["status"] = totalStale > 0 && totalDevices > 0 && (double)totalStale / totalDevices >= 0.30
                        ? "late"
                        : "ok";
                }
            }
        }

        // Overlay open signals into state events
        var activeSignals = openSignals
            .Where(s => s.ResolvedAt == null && !string.Equals(s.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.DetectedAt)
            .Take(25)
            .ToList();
        if (activeSignals.Count > 0)
        {
            var events = stateObj["events"] as JsonArray ?? new JsonArray();
            var nextId = events.Select(e => e?["id"]?.GetValue<int>() ?? 0).DefaultIfEmpty(0).Max();

            foreach (var sig in activeSignals)
            {
                var accName = accountById.TryGetValue(sig.AccountId, out var acc) ? acc.Name : "Customer";
                var ev = new JsonObject
                {
                    ["id"] = ++nextId,
                    ["source"] = "snow",
                    ["title"] = $"{accName}: {sig.Title}",
                    ["detail"] = sig.RecommendedAction ?? sig.SignalKey,
                    ["severity"] = sig.Severity,
                    ["link"] = null,
                    ["priority"] = string.Equals(sig.Severity, "Red", StringComparison.OrdinalIgnoreCase) ? 1 : 2,
                    ["time"] = sig.DetectedAt.ToString("O")
                };
                events.Insert(0, ev);
            }

            stateObj["events"] = events;
        }
    }

    private static void OverlayTech(
        JsonObject techObj,
        IReadOnlyDictionary<Guid, SharedAccount> accountById,
        IReadOnlyDictionary<Guid, string> legacyKeyByAccountId,
        IReadOnlyDictionary<Guid, string> slugByAccountId,
        IReadOnlyDictionary<Guid, List<OrbitPlatformCheck>> checksByAccount,
        IReadOnlyDictionary<Guid, List<OrbitSignal>> signalsByAccount,
        IReadOnlyDictionary<Guid, List<OrbitAccountMetricDaily>> metricsByAccount)
    {
        var scoresObj = techObj["scores"] as JsonObject;
        if (scoresObj is null)
        {
            scoresObj = new JsonObject();
            techObj["scores"] = scoresObj;
        }

        var liveAccountIds = checksByAccount.Keys
            .Concat(signalsByAccount.Keys)
            .Concat(metricsByAccount.Keys)
            .Distinct()
            .ToList();

        foreach (var accountId in liveAccountIds)
        {
            accountById.TryGetValue(accountId, out var acc);
            if (acc is not null && (acc.ArchivedAt is not null || !acc.IsActive))
            {
                continue;
            }

            var targetKey = ResolveTechScoreKey(accountId, acc, scoresObj, legacyKeyByAccountId, slugByAccountId, checksByAccount);
            var scoreNode = scoresObj[targetKey] is JsonObject existing
                ? (JsonObject)existing.DeepClone()
                : new JsonObject();

            var latestCheck = checksByAccount.GetValueOrDefault(accountId)?.FirstOrDefault();
            var acctMetrics = metricsByAccount.GetValueOrDefault(accountId);
            var latestMetric = acctMetrics?.FirstOrDefault();
            var acctSignals = signalsByAccount.GetValueOrDefault(accountId);

            int score;
            if (latestMetric?.TechHealthScore is decimal ths)
            {
                score = (int)Math.Clamp(Math.Round(ths), 0, 100);
            }
            else if (latestMetric is { TotalDeviceCount: > 0 })
            {
                score = (int)Math.Clamp(Math.Round(100.0 * latestMetric.ActiveDeviceCount / latestMetric.TotalDeviceCount), 0, 100);
            }
            else if (latestCheck is not null)
            {
                score = latestCheck.Status.ToLowerInvariant() switch
                {
                    "critical" or "error" => 35,
                    "warning" or "degraded" or "late" => 65,
                    _ => 95
                };
            }
            else
            {
                score = scoreNode["score"]?.GetValue<int>() ?? 50;
            }

            scoreNode["score"] = score;
            scoreNode["band"] = BandForScore(score);
            scoreNode["live"] = true;
            if (!scoreNode.ContainsKey("outOf")) scoreNode["outOf"] = 100;

            if (latestCheck is not null)
            {
                scoreNode["checkedAt"] = latestCheck.CheckedAt.ToString("O");
                scoreNode["sourcePlatform"] = latestCheck.SourcePlatform;
                scoreNode["staleDevices"] = latestCheck.StaleDeviceCount;
                scoreNode["quarantineCount"] = latestCheck.QuarantineCount;
            }

            if (latestMetric is not null)
            {
                scoreNode["totalDevices"] = latestMetric.TotalDeviceCount;
                scoreNode["activeDevices"] = latestMetric.ActiveDeviceCount;
                scoreNode["staleDevices"] = latestMetric.StaleDeviceCount;
                scoreNode["sourcePlatform"] = latestMetric.SourcePlatform;

                if (latestMetric.TotalDeviceCount > 0)
                {
                    var pct = (int)Math.Clamp(Math.Round(100.0 * latestMetric.ActiveDeviceCount / latestMetric.TotalDeviceCount), 0, 100);
                    var invGot = Math.Round(40.0 * pct / 100.0, 1);
                    var parts = scoreNode["parts"] as JsonArray ?? new JsonArray();
                    var invPart = parts.OfType<JsonObject>().FirstOrDefault(p => (string?)p["key"] == "inventory");
                    if (invPart is null)
                    {
                        invPart = new JsonObject
                        {
                            ["key"] = "inventory",
                            ["name"] = "Inventory health",
                            ["max"] = 40
                        };
                        parts.Insert(0, invPart);
                    }
                    invPart["got"] = invGot;
                    invPart["note"] = $"{pct}% of {latestMetric.TotalDeviceCount:N0} devices reporting";
                    scoreNode["parts"] = parts;
                }
            }

            if (acctMetrics is { Count: > 0 })
            {
                var histArr = new JsonArray();
                foreach (var m in acctMetrics.OrderBy(m => m.MetricDate).TakeLast(12))
                {
                    var ms = m.TechHealthScore.HasValue
                        ? (int)Math.Clamp(Math.Round(m.TechHealthScore.Value), 0, 100)
                        : (m.TotalDeviceCount > 0
                            ? (int)Math.Clamp(Math.Round(100.0 * m.ActiveDeviceCount / m.TotalDeviceCount), 0, 100)
                            : score);
                    histArr.Add(new JsonObject
                    {
                        ["d"] = m.MetricDate.ToString("yyyy-MM-dd"),
                        ["s"] = ms
                    });
                }
                scoreNode["hist"] = histArr;
            }

            if (acctSignals is { Count: > 0 })
            {
                var issuesArr = new JsonArray();
                foreach (var sig in acctSignals)
                {
                    issuesArr.Add(new JsonObject
                    {
                        ["text"] = sig.Title,
                        ["level"] = sig.Severity.ToLowerInvariant(),
                        ["do"] = sig.RecommendedAction ?? string.Empty,
                        ["kind"] = sig.SignalKey
                    });
                }
                scoreNode["issues"] = issuesArr;
            }
            else if (latestCheck is not null)
            {
                scoreNode["issues"] = new JsonArray();
            }

            scoresObj[targetKey] = scoreNode;
        }
    }

    private static string ResolveTechScoreKey(
        Guid accountId,
        SharedAccount? acc,
        JsonObject scoresObj,
        IReadOnlyDictionary<Guid, string> legacyKeyByAccountId,
        IReadOnlyDictionary<Guid, string> slugByAccountId,
        IReadOnlyDictionary<Guid, List<OrbitPlatformCheck>> checksByAccount)
    {
        if (legacyKeyByAccountId.TryGetValue(accountId, out var lk) && scoresObj.ContainsKey(lk))
            return lk;

        if (slugByAccountId.TryGetValue(accountId, out var slug))
        {
            var atlasKey = $"atlas:{slug}";
            if (scoresObj.ContainsKey(atlasKey))
                return atlasKey;
        }

        if (acc is not null)
        {
            var suffix = ":" + acc.Name.Trim();
            var matchingKey = scoresObj
                .Select(p => p.Key)
                .FirstOrDefault(k => k.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (matchingKey is not null)
                return matchingKey;
        }

        if (!string.IsNullOrWhiteSpace(lk))
            return lk;

        if (!string.IsNullOrWhiteSpace(slug))
            return $"atlas:{slug}";

        var platform = checksByAccount.GetValueOrDefault(accountId)?.FirstOrDefault()?.SourcePlatform;
        return string.Equals(platform, "Aternity", StringComparison.OrdinalIgnoreCase)
            ? $"aternity:{accountId:N}"
            : $"atlas:{accountId:N}";
    }

    private static string MapCheckStatus(string? status) => (status ?? string.Empty).ToLowerInvariant() switch
    {
        "critical" or "error" => "error",
        "warning" or "degraded" or "late" => "late",
        _ => "ok"
    };

    private static SharedAccount? ResolveAccount(
        string? legacyKey,
        string slugOrId,
        string name,
        IReadOnlyDictionary<string, SharedAccount> byLegacy,
        IReadOnlyDictionary<string, SharedAccount> bySlug,
        IReadOnlyDictionary<string, SharedAccount> byName)
    {
        if (!string.IsNullOrWhiteSpace(legacyKey) && byLegacy.TryGetValue(legacyKey, out var acc))
            return acc;
        if (!string.IsNullOrWhiteSpace(slugOrId) && byLegacy.TryGetValue($"atlas:{slugOrId}", out acc))
            return acc;
        if (!string.IsNullOrWhiteSpace(slugOrId) && bySlug.TryGetValue(slugOrId, out acc))
            return acc;
        if (!string.IsNullOrWhiteSpace(name) && byName.TryGetValue(name.Trim(), out acc))
            return acc;
        return null;
    }

    private static string BandForScore(int score) => score >= 75 ? "green" : score >= 50 ? "amber" : "red";
}
