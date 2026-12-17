using System.Globalization;
using System.Text.RegularExpressions;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData.ReleaseNotes;

/// <summary>One release found on a release notes page: its version and release date.</summary>
public sealed record ProductRelease(string Version, DateOnly ReleaseDate);

/// <summary>One release of a product with its own release notes: the page text from its date line to the next release.</summary>
public sealed record ProductReleaseNotes(string Version, DateOnly ReleaseDate, string Notes, string PageUrl, string PageTitle, DateTimeOffset CheckedAt);

/// <summary>A product's newest release across its stored release notes pages, and every release found (newest first).</summary>
public sealed record LatestProductRelease(
    string Vendor,
    string ProductSlug,
    string ProductName,
    string Version,
    DateOnly ReleaseDate,
    string PageUrl,
    string PageTitle,
    DateTimeOffset CheckedAt,
    IReadOnlyList<ProductRelease> Versions);

/// <summary>
/// Reads versions out of a release notes page's text. On docs.flexera.com each release is a heading
/// holding the version (e.g. "26.4.0") followed within a few lines by "Release date: 2026-12-03".
/// A version only counts when its release date follows, so a version mentioned in passing is ignored.
/// Versions compare part by part as numbers, so 26.10 is newer than 26.9.
/// </summary>
public static partial class ReleaseVersions
{
    private const int LookAheadLines = 4;
    private const int MaxReleases = 500;

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "MMMM d, yyyy", "MMMM d yyyy", "d MMMM yyyy", "MMM d, yyyy", "MMM d yyyy", "d MMM yyyy",
    ];

    public static IReadOnlyList<ProductRelease> Parse(string? text) => Sections(text).Select(s => s.Release).ToList();

    /// <summary>Each release on a page with its notes: the lines after its date, up to the next version heading.</summary>
    public static IReadOnlyList<(ProductRelease Release, string Notes)> Sections(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var lines = text.Split('\n').Select(Clean).ToArray();
        // Every dated version heading: (heading line, date line, version, date). A version heading only counts with
        // its date, so a note line that ends in a version ("Supports 6.4.2") neither starts nor ends a section.
        var dated = new List<(int Heading, int DateLine, string Version, DateOnly Released)>();
        for (var i = 0; i < lines.Length; i++)
        {
            var version = VersionLineRegex().Match(lines[i]);
            if (!version.Success) continue;

            for (var j = i + 1; j < lines.Length && j <= i + LookAheadLines; j++)
            {
                if (VersionLineRegex().IsMatch(lines[j])) break;
                var date = DateLineRegex().Match(lines[j]);
                if (!date.Success) continue;
                if (TryDate(date.Groups[1].Value, out var released)) dated.Add((i, j, version.Groups[1].Value, released));
                break;
            }
        }

        var found = new List<(ProductRelease Release, string Notes)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var k = 0; k < dated.Count && found.Count < MaxReleases; k++)
        {
            var (_, dateLine, v, released) = dated[k];
            if (!seen.Add(v)) continue;
            var end = k + 1 < dated.Count ? dated[k + 1].Heading : lines.Length;
            var notes = string.Join("\n", lines[(dateLine + 1)..end].Where(l => l.Length > 0));
            found.Add((new ProductRelease(v, released), notes));
        }

        return found;
    }

    /// <summary>Compares dotted versions part by part as numbers; a missing part counts as 0.</summary>
    public static int Compare(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var p = i < x.Length && long.TryParse(x[i], NumberStyles.None, CultureInfo.InvariantCulture, out var xp) ? xp : 0;
            var q = i < y.Length && long.TryParse(y[i], NumberStyles.None, CultureInfo.InvariantCulture, out var yq) ? yq : 0;
            if (p != q) return p.CompareTo(q);
        }
        return 0;
    }

    /// <summary>
    /// Which product a page belongs to. docs.flexera.com keeps one page per product and major version inside a
    /// product family's folder (snow-inventory/snow-inventory-agent-for-linux-7/), with older releases on sub pages
    /// under it (…-linux-7/&lt;sub page&gt;/). So the product is the page right under the family folder, without its
    /// major version: the Windows, macOS and Linux agents stay apart, and an older major's page or a sub page adds its
    /// history to the same product. Name is the product page's title, or null for a sub page (it has its own title).
    /// Pages without a family folder fall back to the folder or product name.
    /// </summary>
    public static (string Slug, string? Name) Product(SharedVendorReleaseNote note)
    {
        var segments = Uri.TryCreate(note.Url, UriKind.Absolute, out var uri)
            ? uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            : [];
        var family = string.IsNullOrWhiteSpace(note.ProductSlug) ? -1 : Array.LastIndexOf(segments, note.ProductSlug);
        if (family < 0 || family + 1 >= segments.Length)
        {
            var product = string.IsNullOrWhiteSpace(note.ProductSlug) ? note.ProductName : note.ProductSlug;
            return (product, string.IsNullOrWhiteSpace(note.ProductName) ? product : note.ProductName);
        }

        var page = TrailingMajorRegex().Replace(segments[family + 1], string.Empty);
        var isProductPage = family + 2 == segments.Length;
        var title = TrailingMajorRegex().Replace((note.Title ?? string.Empty).Trim(), string.Empty).Trim();
        return (page, isProductPage && title.Length > 0 ? title : null);
    }

    /// <summary>
    /// Every release of one product (by the slug <see cref="Product"/> gives), newest first, each with its notes and
    /// the page it came from. A version on two pages is kept from the page checked last.
    /// </summary>
    public static IReadOnlyList<ProductReleaseNotes> History(IEnumerable<SharedVendorReleaseNote> notes, string productSlug)
    {
        var byVersion = new Dictionary<string, ProductReleaseNotes>(StringComparer.Ordinal);
        foreach (var note in notes.OrderBy(n => n.LastCheckedAt))
        {
            if (!string.Equals(Product(note).Slug, productSlug, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var (release, text) in Sections(note.ContentText))
            {
                byVersion[release.Version] = new ProductReleaseNotes(release.Version, release.ReleaseDate, text, note.Url, note.Title, note.LastCheckedAt);
            }
        }
        return byVersion.Values.OrderByDescending(v => v.Version, Comparer<string>.Create(Compare)).ToList();
    }

    /// <summary>The newest release of each product (vendor + product), across all of its pages, with every release found.</summary>
    public static IReadOnlyList<LatestProductRelease> Latest(IEnumerable<SharedVendorReleaseNote> notes)
    {
        var best = new Dictionary<string, LatestProductRelease>(StringComparer.OrdinalIgnoreCase);
        var all = new Dictionary<string, Dictionary<string, ProductRelease>>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes)
        {
            var (product, productName) = Product(note);
            if (string.IsNullOrWhiteSpace(product)) continue;
            var key = $"{note.Vendor}|{product}";
            if (productName is not null) names[key] = productName;

            foreach (var r in Parse(note.ContentText))
            {
                if (!all.TryGetValue(key, out var versions)) all[key] = versions = new(StringComparer.Ordinal);
                versions.TryAdd(r.Version, r);

                if (best.TryGetValue(key, out var current))
                {
                    var cmp = Compare(r.Version, current.Version);
                    if (cmp < 0 || (cmp == 0 && r.ReleaseDate <= current.ReleaseDate)) continue;
                }

                best[key] = new LatestProductRelease(
                    note.Vendor,
                    product,
                    product,
                    r.Version,
                    r.ReleaseDate,
                    note.Url,
                    note.Title,
                    note.LastCheckedAt,
                    []);
            }
        }

        return best
            .Select(b => b.Value with
            {
                // Named by the product's own page; only a sub page synced so far: its slug in words
                ProductName = names.TryGetValue(b.Key, out var name) ? name : Words(b.Value.ProductSlug),
                Versions = all[b.Key].Values.OrderByDescending(v => v.Version, Comparer<string>.Create(Compare)).ToList(),
            })
            .OrderBy(l => l.Vendor, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Words(string slug) => string.Join(' ', slug.Split('-', StringSplitOptions.RemoveEmptyEntries)
        .Select((w, i) => i > 0 && w is "for" or "and" or "of" ? w : char.ToUpperInvariant(w[0]) + w[1..]));

    private static string Clean(string line) =>
        SpacesRegex().Replace(line.Replace("\u200B", string.Empty).Replace('\u00A0', ' '), " ").Trim();

    private static bool TryDate(string raw, out DateOnly date)
    {
        var s = raw.Trim().TrimEnd('.');
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            date = DateOnly.FromDateTime(dt);
            return true;
        }
        date = default;
        return false;
    }

    // A heading that ends in a version, e.g. "26.4.0", "Version 6.4.2" or "Snow Integration Manager 6.4".
    [GeneratedRegex(@"^(?:[A-Za-z][\w .&()/+-]{0,80}\s)?v?(\d{1,4}(?:\.\d{1,6}){1,3})$", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex VersionLineRegex();

    [GeneratedRegex(@"^Release(?:d|\s+date)\s*(?:on)?\s*:?\s*(.{6,40})$", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex DateLineRegex();

    // "-7" at the end of a page slug, or " 7" at the end of its title: the major version that page covers.
    [GeneratedRegex(@"[-\s]\d{1,4}$", RegexOptions.None, 1000)]
    private static partial Regex TrailingMajorRegex();

    [GeneratedRegex(@"\s+", RegexOptions.None, 1000)]
    private static partial Regex SpacesRegex();
}
