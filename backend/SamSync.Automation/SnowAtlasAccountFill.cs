using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>
/// Issue #435: what a Snow Atlas reading fills in on the customer's SAMSync account.
/// Device count: the reading's active devices, unless someone typed a count by hand (a hand edit wins, like the account manager).
/// Licences: each one is a product on the account, with a renewal holding its dates and quantity, so renewal tracking
/// treats it like a product added by hand. A licence that's gone from Snow Atlas is marked ended, never deleted.
/// Only reads Snow Atlas; nothing is sent anywhere.
/// </summary>
public static class SnowAtlasAccountFill
{
    public const string Source = "SnowAtlas";
    private const string CatalogueSet = "Snow Atlas", CatalogueVendor = "Flexera", DefaultProductName = "Snow Atlas licence";

    public static async Task FillDeviceCountAsync(SamSyncDbContext db, Guid accountId, int activeDevices, DateTimeOffset readAt, CancellationToken ct, string source = Source)
    {
        var profile = await db.AccountProfiles.FirstOrDefaultAsync(p => p.AccountId == accountId, ct);
        if (profile is null)
        {
            profile = new SamAccountProfile { AccountId = accountId, CreatedAt = readAt };
            db.AccountProfiles.Add(profile);
        }
        else if (profile.ArchivedAt is not null)
        {
            return;
        }

        // Filled when empty, when it came from the same source before, or when it's the 0 the database used to put in (never set: no date)
        var fillable = profile.DeviceCount is null || profile.DeviceCountSource == source || (profile.DeviceCount == 0 && profile.DeviceCountSetAt is null);
        if (!fillable) return;

        profile.DeviceCount = activeDevices;
        profile.DeviceCountSource = source;
        profile.DeviceCountSetAt = readAt;
        profile.UpdatedAt = readAt;
    }

    /// <param name="licences">The reading's "licences" list: ref, product, quantity, start, end.</param>
    public static async Task FillLicencesAsync(
        SamSyncDbContext db,
        Guid accountId,
        JsonArray licences,
        DateTimeOffset readAt,
        CancellationToken ct,
        string source = Source,
        string? catalogueSet = null,
        string? notePrefix = null)
    {
        var effectiveSet = string.IsNullOrWhiteSpace(catalogueSet) ? CatalogueSet : catalogueSet;
        var effectiveNotePrefix = string.IsNullOrWhiteSpace(notePrefix) ? "From Snow Atlas licence " : notePrefix;
        var today = LondonClock.Date(readAt);
        var read = licences.OfType<JsonObject>()
            .Select(l => (Ref: Text(l, "ref", 200), Product: Text(l, "product", 200) ?? DefaultProductName, Quantity: Count(l, "quantity"), Start: Date(l, "start"), End: Date(l, "end")))
            .Where(l => l.Ref is not null)
            .GroupBy(l => l.Ref!, StringComparer.Ordinal).Select(g => g.First())
            .ToList();

        var existing = await db.AccountProducts
            .Where(p => p.AccountId == accountId && p.Source == source && p.ArchivedAt == null)
            .ToListAsync(ct);
        var productIds = existing.Select(p => p.Id).ToList();
        var links = await db.RenewalProducts.Where(l => productIds.Contains(l.AccountProductId)).ToListAsync(ct);
        var renewalIds = links.Select(l => l.RenewalId).ToList();
        var renewals = await db.AccountRenewals.Where(r => renewalIds.Contains(r.Id) && r.ArchivedAt == null).ToDictionaryAsync(r => r.Id, ct);
        SharedAccountRenewal? RenewalOf(Guid productId) =>
            links.Where(l => l.AccountProductId == productId).Select(l => renewals.GetValueOrDefault(l.RenewalId)).FirstOrDefault(r => r is not null);

        foreach (var licence in read)
        {
            var product = existing.FirstOrDefault(p => p.SourceRef == licence.Ref);
            if (product is null)
            {
                product = new SharedAccountProduct
                {
                    Id = Guid.NewGuid(),
                    AccountId = accountId,
                    ProductId = (await FindOrAddCatalogueProductAsync(db, licence.Product, effectiveSet, readAt, ct)).Id,
                    Source = source,
                    SourceRef = licence.Ref,
                    CreatedAt = readAt,
                };
                db.AccountProducts.Add(product);
                existing.Add(product);
            }
            product.OrderRef = licence.Ref;
            product.EndedAt = null;   // back in the source platform
            product.UpdatedAt = readAt;

            // Renewal tracking needs an end date; a licence without one is still listed as a product
            if (licence.End is not DateOnly end) continue;
            var renewal = RenewalOf(product.Id);
            if (renewal is null)
            {
                renewal = new SharedAccountRenewal
                {
                    Id = Guid.NewGuid(),
                    AccountId = accountId,
                    Source = "connector",
                    Note = effectiveNotePrefix + licence.Ref,
                    CreatedAt = readAt,
                };
                db.AccountRenewals.Add(renewal);
                var link = new SharedRenewalProduct { RenewalId = renewal.Id, AccountProductId = product.Id };
                db.RenewalProducts.Add(link);
                links.Add(link);
                renewals[renewal.Id] = renewal;
            }
            renewal.StartDate = licence.Start ?? (renewal.StartDate != default ? renewal.StartDate : today);
            renewal.EndDate = end;
            renewal.LicenseCount = licence.Quantity ?? renewal.LicenseCount;
            // A renewed licence (a later end date) is live again; one past its end is expired, as the daily renewal job would mark it
            renewal.IsExpired = end < today;
            renewal.UpdatedAt = readAt;
            foreach (var link in links.Where(l => l.AccountProductId == product.Id && l.RenewalId == renewal.Id)) link.LicenseCount = licence.Quantity;
        }

        var seen = read.Select(l => l.Ref).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in existing.Where(p => p.EndedAt is null && !seen.Contains(p.SourceRef)))
        {
            gone.EndedAt = readAt;
            gone.UpdatedAt = readAt;
            if (RenewalOf(gone.Id) is { } renewal)
            {
                renewal.IsExpired = true;
                renewal.UpdatedAt = readAt;
            }
        }
    }

    public const string UnknownPublisher = "Publisher not given";

    /// <summary>
    /// Issue #548: today's licence position per publisher (the licence's vendor), saved once a day per customer, so Sync can draw
    /// the trend and ORBIT can note compliance drift. Owned: the quantities of licences that haven't ended. Required and shortfall
    /// come from the compliance summary (licenseRequirement against licensesPurchased per application), and stay null without one.
    /// </summary>
    public static async Task FillLicencePositionsAsync(SamSyncDbContext db, Guid accountId, Guid connectionId, JsonArray licences, JsonArray? compliance, DateTimeOffset readAt, CancellationToken ct)
    {
        var today = LondonClock.Date(readAt);
        var existing = await db.LicencePositions.Where(p => p.AccountId == accountId && p.Source == Source && p.SnapshotDate == today).ToListAsync(ct);
        foreach (var (publisher, owned, required, shortfall) in Positions(licences, compliance, today))
        {
            // Local too: two readings for one customer in one batch would otherwise add the same day twice
            var row = existing.FirstOrDefault(p => p.Publisher == publisher)
                ?? db.LicencePositions.Local.FirstOrDefault(p => p.AccountId == accountId && p.Source == Source && p.SnapshotDate == today && p.Publisher == publisher);
            if (row is null)
            {
                row = new SharedLicencePosition { AccountId = accountId, Source = Source, Publisher = publisher, SnapshotDate = today };
                db.LicencePositions.Add(row);
            }
            row.LicencesOwned = owned;
            row.LicencesRequired = required;
            row.Shortfall = shortfall;
            row.ConnectionId = connectionId;
            row.UpdatedAt = readAt;
        }
    }

    public static List<(string Publisher, int Owned, int? Required, int? Shortfall)> Positions(JsonArray licences, JsonArray? compliance, DateOnly today)
    {
        var apps = (compliance ?? []).OfType<JsonObject>()
            .Select(c => (App: Text(c, "application", 200), Purchased: Count(c, "purchased"), Required: Count(c, "required")))
            .Where(c => c.App is not null && c.Required is not null)
            .GroupBy(c => c.App!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return licences.OfType<JsonObject>()
            .Where(l => Text(l, "ref", 200) is not null && !(Date(l, "end") < today))
            .GroupBy(l => Text(l, "vendor", 200) ?? UnknownPublisher, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var mine = g.Select(l => Text(l, "application", 200)).OfType<string>().Distinct(StringComparer.Ordinal)
                    .Where(apps.ContainsKey).Select(a => apps[a]).ToList();
                return (g.Key,
                    g.Sum(l => Count(l, "quantity") ?? 0),
                    mine.Count == 0 ? (int?)null : mine.Sum(a => a.Required!.Value),
                    mine.Count == 0 ? (int?)null : mine.Sum(a => Math.Max(0, a.Required!.Value - (a.Purchased ?? 0))));
            })
            .OrderBy(p => p.Item1, StringComparer.Ordinal).ToList();
    }

    // shared.products is one catalogue keyed by name (uq_products_product_name)
    private static async Task<SharedProduct> FindOrAddCatalogueProductAsync(SamSyncDbContext db, string name, string catalogueSet, DateTimeOffset now, CancellationToken ct)
    {
        var found = db.Products.Local.FirstOrDefault(p => p.ProductName == name)
            ?? await db.Products.FirstOrDefaultAsync(p => p.ProductName == name, ct);
        if (found is not null) return found;
        var added = new SharedProduct { Id = Guid.NewGuid(), ProductName = name, ProductSet = catalogueSet, ProductVendor = CatalogueVendor, CreatedAt = now, UpdatedAt = now };
        db.Products.Add(added);
        return added;
    }

    private static string? Text(JsonObject o, string key, int max) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? (s.Trim().Length <= max ? s.Trim() : s.Trim()[..max]) : null;

    private static int? Count(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : null;

    private static DateOnly? Date(JsonObject o, string key) =>
        Text(o, key, 40) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
            ? DateOnly.FromDateTime(d.UtcDateTime) : null;
}
