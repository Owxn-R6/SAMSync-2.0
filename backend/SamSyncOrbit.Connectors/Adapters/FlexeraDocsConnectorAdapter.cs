using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

/// <summary>
/// Reads Flexera's public release notes (docs.flexera.com, a static documentation site) once a day.
/// No sign-in: the site's sitemap lists every page, so there is no crawling.
///
/// NOTE: docs.flexera.com's firewall refuses plain HTTP clients, so FlexeraDocs is now push-only (see
/// ConnectorSyncWorker.PushOnlyPlatforms) and the pages come from the release notes job in backend/SamSync.FlexeraCases,
/// which reuses ParseSitemap and FlexeraReleaseNotePage.Parse from here. The poll path stays for sites that allow it.
///
/// The poller calls this every few minutes and each call reads one batch of pages, so a single
/// call never runs long. The watermark remembers where the sweep is; once every page has been
/// read, calls do nothing until <c>sweepHours</c> after the sweep began. Each record is one page,
/// keyed by its URL, with a SHA-256 of its text so the pipeline can tell when a page changed.
///
/// Settings (connection metadata_json, all optional): pathPrefix, sitemapPath, batchSize, delayMs, sweepHours.
/// </summary>
public sealed partial class FlexeraDocsConnectorAdapter : ConnectorAdapterBase
{
    public const string Platform = "FlexeraDocs";
    public const string UserAgent = "SAMSync-ReleaseNotesSync/1.0";

    internal const int MaxTextChars = 1_000_000;
    internal const int MaxHtmlChars = 2_000_000;

    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public FlexeraDocsConnectorAdapter(
        OutboundUrlValidator urlValidator,
        IConnectorHttpClientFactory? httpClientFactory = null,
        TimeProvider? timeProvider = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
        : base(urlValidator, httpClientFactory)
    {
        _time = timeProvider ?? TimeProvider.System;
        _delay = delay ?? ((d, ct) => Task.Delay(d, ct));
    }

    public override string PlatformType => Platform;

    public override async Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var started = _time.GetTimestamp();
        var settings = FlexeraDocsSettings.Read(ctx.MetadataJson);
        var (urls, status, ssrf, err) = await ReadSitemapAsync(ctx, settings, ct);
        var latency = (int)_time.GetElapsedTime(started).TotalMilliseconds;

        if (ssrf is not null)
        {
            return new ConnectorTestResult(false, null, latency, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true);
        }
        if (err is not null)
        {
            return new ConnectorTestResult(false, status, latency, err);
        }

        return urls.Count == 0
            ? new ConnectorTestResult(false, status, latency, $"The sitemap lists no pages under {settings.PathPrefix}.")
            : new ConnectorTestResult(true, status, latency, $"Found {urls.Count} release notes page(s) under {settings.PathPrefix}.");
    }

    public override async Task<ConnectorPollResult> PollDatasetAsync(
        ConnectorConnectionContext ctx,
        ConnectorPollRequest request,
        CancellationToken ct = default)
    {
        if (!string.Equals(request.DatasetKey?.Trim(), FlexeraDatasets.ReleaseNotes, StringComparison.OrdinalIgnoreCase))
        {
            return new ConnectorPollResult(false, [], request.Watermark, null, $"FlexeraDocs has no dataset '{request.DatasetKey}'.");
        }

        var settings = FlexeraDocsSettings.Read(ctx.MetadataJson);
        var now = _time.GetUtcNow();
        var sweep = SweepState.Parse(request.Watermark);

        if (sweep is { IsDone: true } && sweep.StartedAt.AddHours(settings.SweepHours) > now)
        {
            return new ConnectorPollResult(true, [], request.Watermark, 200,
                $"Release notes were read in full at {sweep.StartedAt:u}; the next read starts {settings.SweepHours} hour(s) after that.");
        }

        if (sweep is null || sweep.IsDone)
        {
            sweep = new SweepState(now, 0, IsDone: false);
        }

        var (urls, status, ssrf, err) = await ReadSitemapAsync(ctx, settings, ct);
        if (ssrf is not null)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true);
        }
        if (err is not null)
        {
            return new ConnectorPollResult(false, [], request.Watermark, status, err);
        }
        if (urls.Count == 0)
        {
            // An empty list means the site changed shape, not that every release note vanished.
            return new ConnectorPollResult(false, [], request.Watermark, status, $"The sitemap lists no pages under {settings.PathPrefix}.");
        }

        var start = Math.Clamp(sweep.NextIndex, 0, urls.Count);
        var end = Math.Min(urls.Count, start + settings.BatchSize);
        var records = new List<ConnectorPolledRecord>(end - start);

        for (var i = start; i < end; i++)
        {
            await _delay(TimeSpan.FromMilliseconds(settings.DelayMs), ct);

            var url = urls[i];
            var (ok, pageStatus, body, _, pageSsrf, pageErr) = await SendValidatedAsync(
                ctx, HttpMethod.Get, url, null, null, ct, accept: "text/html", userAgent: UserAgent);
            if (pageSsrf is not null)
            {
                return new ConnectorPollResult(false, records, request.Watermark, null, ScrubForContext(pageSsrf.Message, ctx.Credentials), BlockedBySsrf: true);
            }
            if (!ok)
            {
                if (pageStatus == 404)
                {
                    continue; // listed but gone; the next sweep's sitemap will drop it
                }

                // Keep what was read; the next call carries on from this page.
                var partial = new SweepState(sweep.StartedAt, i, IsDone: false).ToJson();
                return new ConnectorPollResult(false, records, partial, pageStatus == 0 ? null : pageStatus, pageErr);
            }

            var page = FlexeraReleaseNotePage.Parse(url, settings.PathPrefix, body);
            records.Add(new ConnectorPolledRecord(
                ExternalId: url,
                PayloadJson: JsonSerializer.Serialize(page, JsonOptions),
                SourceUpdatedAt: null));
        }

        var next = end >= urls.Count
            ? new SweepState(sweep.StartedAt, urls.Count, IsDone: true)
            : new SweepState(sweep.StartedAt, end, IsDone: false);

        return new ConnectorPollResult(
            Succeeded: true,
            Records: records,
            NextWatermark: next.ToJson(),
            HttpStatusCode: 200,
            Message: next.IsDone
                ? $"Read release notes pages {start + 1}-{end} of {urls.Count}; this sweep is complete."
                : $"Read release notes pages {start + 1}-{end} of {urls.Count}; the next call carries on.");
    }

    private async Task<(IReadOnlyList<string> Urls, int? Status, ConnectorSsrfException? Ssrf, string? Error)> ReadSitemapAsync(
        ConnectorConnectionContext ctx,
        FlexeraDocsSettings settings,
        CancellationToken ct)
    {
        if (!Uri.TryCreate(NormalizeBaseUrl(ctx.BaseUrl), UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps)
        {
            return ([], null, null, "Base URL must be an absolute https address, such as https://docs.flexera.com.");
        }

        var sitemapUrl = CombineUrl(ctx.BaseUrl, settings.SitemapPath);
        var (ok, status, body, _, ssrf, err) = await SendValidatedAsync(
            ctx, HttpMethod.Get, sitemapUrl, null, null, ct, accept: "application/xml", userAgent: UserAgent);
        if (ssrf is not null)
        {
            return ([], null, ssrf, null);
        }
        if (!ok)
        {
            return ([], status == 0 ? null : status, null, err);
        }

        try
        {
            return (ParseSitemap(body, baseUri, settings.PathPrefix), status, null, null);
        }
        catch (XmlException)
        {
            return ([], status, null, "The sitemap is not valid XML.");
        }
    }

    /// <summary>
    /// Page addresses from a sitemap, kept only when they are https, on the connection's own host and
    /// under the path prefix (so a sitemap can never send the reader anywhere else). The prefix page itself
    /// is only an introduction, so it is left out. Sorted, so a sweep reads pages in a stable order.
    /// </summary>
    public static IReadOnlyList<string> ParseSitemap(string xml, Uri baseUri, string pathPrefix)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 20_000_000,
        };

        var found = new SortedSet<string>(StringComparer.Ordinal);
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "loc")
            {
                continue;
            }

            var raw = reader.ReadElementContentAsString().Trim();
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !string.Equals(uri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                !uri.IsDefaultPort)
            {
                continue;
            }

            var path = uri.AbsolutePath;
            if (!path.StartsWith(pathPrefix, StringComparison.Ordinal) || path.Length <= pathPrefix.Length || path.Contains("/../", StringComparison.Ordinal))
            {
                continue;
            }

            found.Add($"https://{uri.Host.ToLowerInvariant()}{path}");
        }

        return found.ToList();
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal sealed record SweepState(DateTimeOffset StartedAt, int NextIndex, bool IsDone)
    {
        public static SweepState? Parse(string? watermark)
        {
            if (string.IsNullOrWhiteSpace(watermark))
            {
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(watermark);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("sweepStartedAt", out var startedEl) ||
                    !DateTimeOffset.TryParse(startedEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var started))
                {
                    return null;
                }

                var next = root.TryGetProperty("nextIndex", out var nextEl) && nextEl.TryGetInt32(out var n) ? n : 0;
                var done = root.TryGetProperty("done", out var doneEl) && doneEl.ValueKind == JsonValueKind.True;
                return new SweepState(started, Math.Max(0, next), done);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public string ToJson()
            => JsonSerializer.Serialize(new
            {
                sweepStartedAt = StartedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                nextIndex = NextIndex,
                done = IsDone,
            });
    }
}

public static class FlexeraDatasets
{
    public const string ReleaseNotes = "release_notes";
}

/// <summary>Settings for a FlexeraDocs connection, read from its metadata_json. Out-of-range values fall back to safe ones.</summary>
public sealed record FlexeraDocsSettings(string PathPrefix, string SitemapPath, int BatchSize, int DelayMs, int SweepHours)
{
    public const string DefaultPathPrefix = "/release-notes/on-premises/";
    public const string DefaultSitemapPath = "/release-notes/sitemap.xml";

    public static FlexeraDocsSettings Read(string? metadataJson)
    {
        string? prefix = null, sitemap = null;
        int? batch = null, delay = null, sweep = null;

        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(metadataJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var r = doc.RootElement;
                    prefix = r.TryGetProperty("pathPrefix", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    sitemap = r.TryGetProperty("sitemapPath", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                    batch = r.TryGetProperty("batchSize", out var b) && b.TryGetInt32(out var bi) ? bi : null;
                    delay = r.TryGetProperty("delayMs", out var d) && d.TryGetInt32(out var di) ? di : null;
                    sweep = r.TryGetProperty("sweepHours", out var w) && w.TryGetInt32(out var wi) ? wi : null;
                }
            }
            catch (JsonException)
            {
                // Bad metadata: use the defaults.
            }
        }

        return new FlexeraDocsSettings(
            PathPrefix: CleanPath(prefix, DefaultPathPrefix, trailingSlash: true),
            SitemapPath: CleanPath(sitemap, DefaultSitemapPath, trailingSlash: false),
            BatchSize: Math.Clamp(batch ?? 30, 1, 100),
            DelayMs: Math.Clamp(delay ?? 500, 250, 5000),
            SweepHours: Math.Clamp(sweep ?? 24, 1, 168));
    }

    private static string CleanPath(string? raw, string fallback, bool trailingSlash)
    {
        var path = raw?.Trim();
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains("..", StringComparison.Ordinal) || path.Contains('?') || path.Contains('#') || path.Contains('\\'))
        {
            return fallback;
        }

        return trailingSlash && !path.EndsWith('/') ? path + "/" : path;
    }
}

/// <summary>One release notes page as it is kept: where it is, which product, its title, its text, and a hash of the text.</summary>
public sealed partial record FlexeraReleaseNotePage(
    string Url,
    string ProductSlug,
    string ProductName,
    string PageSlug,
    string Title,
    string ContentText,
    string ContentHtml,
    string ContentSha256)
{
    /// <summary>
    /// Reads a Docusaurus page: the product comes from the URL (/release-notes/on-premises/&lt;product&gt;/&lt;page&gt;/)
    /// and the breadcrumbs, the title from the h1, and the content from the article with its navigation removed.
    /// The hash is over the text, not the HTML, so a site rebuild that only renames CSS classes is not a change.
    /// </summary>
    public static FlexeraReleaseNotePage Parse(string url, string pathPrefix, string html)
    {
        var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url;
        var rest = path.Length > pathPrefix.Length && path.StartsWith(pathPrefix, StringComparison.Ordinal)
            ? path[pathPrefix.Length..]
            : path.TrimStart('/');
        var segments = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var productSlug = segments.Length > 1 ? segments[0] : string.Empty;
        var pageSlug = segments.Length > 0 ? segments[^1] : string.Empty;

        var article = FirstGroup(ArticleRegex(), html) ?? FirstGroup(MainRegex(), html) ?? string.Empty;
        var breadcrumbs = BreadcrumbNames(article);

        var title = HtmlToText(FirstGroup(H1Regex(), article) ?? FirstGroup(TitleRegex(), html) ?? string.Empty).Trim();
        if (title.Length == 0)
        {
            title = Humanize(pageSlug);
        }

        // The product is the breadcrumb just before the page itself, when there is one.
        var productName = breadcrumbs.Count >= 2 ? breadcrumbs[^2] : string.Empty;
        if (productName.Length == 0 || string.Equals(productName, "Product release notes", StringComparison.OrdinalIgnoreCase))
        {
            productName = Humanize(productSlug);
        }

        var content = StripRegex().Replace(article, string.Empty).Trim();
        var text = HtmlToText(content);
        if (text.Length > FlexeraDocsConnectorAdapter.MaxTextChars) text = text[..FlexeraDocsConnectorAdapter.MaxTextChars];
        if (content.Length > FlexeraDocsConnectorAdapter.MaxHtmlChars) content = content[..FlexeraDocsConnectorAdapter.MaxHtmlChars];

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        return new FlexeraReleaseNotePage(url, productSlug, productName, pageSlug, title, text, content, hash);
    }

    internal static string HtmlToText(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var s = ScriptStyleRegex().Replace(html, " ");
        s = BlockEndRegex().Replace(s, "\n");
        s = TagRegex().Replace(s, " ");
        s = WebUtility.HtmlDecode(s);

        var lines = s.Split('\n')
            .Select(l => SpacesRegex().Replace(l, " ").Trim())
            .Where(l => l.Length > 0);
        return string.Join("\n", lines);
    }

    private static List<string> BreadcrumbNames(string article)
    {
        var nav = FirstGroup(BreadcrumbNavRegex(), article);
        if (nav is null)
        {
            return [];
        }

        return BreadcrumbItemRegex().Matches(nav)
            .Select(m => HtmlToText(m.Groups[1].Value).Trim())
            .Where(t => t.Length > 0)
            .ToList();
    }

    private static string? FirstGroup(Regex regex, string input)
    {
        var m = regex.Match(input);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string Humanize(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return string.Empty;
        }

        var words = slug.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w is "sap" or "ui" ? w.ToUpperInvariant() : char.ToUpperInvariant(w[0]) + w[1..]);
        return string.Join(' ', words);
    }

    [GeneratedRegex(@"<article\b[^>]*>(.*?)</article>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex ArticleRegex();

    [GeneratedRegex(@"<main\b[^>]*>(.*?)</main>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex MainRegex();

    [GeneratedRegex(@"<h1\b[^>]*>(.*?)</h1>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex H1Regex();

    [GeneratedRegex(@"<title\b[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex TitleRegex();

    [GeneratedRegex(@"<nav\b[^>]*aria-label=""[Bb]readcrumbs""[^>]*>(.*?)</nav>", RegexOptions.Singleline, 2000)]
    private static partial Regex BreadcrumbNavRegex();

    [GeneratedRegex(@"<li\b[^>]*>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex BreadcrumbItemRegex();

    // Navigation, the page footer (tags, edit links), scripts, styles, buttons and forms are not release notes.
    [GeneratedRegex(@"<(nav|footer|script|style|noscript|button|form|iframe|svg)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex StripRegex();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex ScriptStyleRegex();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|tr|h[1-6]|pre|blockquote|section|table|ul|ol|dt|dd)>", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex BlockEndRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.None, 2000)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[ \t\r\f\v ]+", RegexOptions.None, 2000)]
    private static partial Regex SpacesRegex();
}
