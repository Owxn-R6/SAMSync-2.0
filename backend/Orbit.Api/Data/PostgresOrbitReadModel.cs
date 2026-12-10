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
        }
    }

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
