using SamSyncOrbit.SharedData.ReleaseNotes;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class FlexeraDocsConnectorAdapterTests
{
    private const string Base = "https://docs.flexera.com";

    private static string Sitemap(params string[] locs)
        => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">" +
           string.Concat(locs.Select(l => $"<url><loc>{l}</loc><changefreq>weekly</changefreq></url>")) +
           "</urlset>";

    private const string PageHtml = """
        <html><head><title>Snow Integration Manager 6 | Flexera</title><script>var x = 1;</script></head>
        <body><nav class="navbar">Top nav</nav>
        <main><article>
          <nav aria-label="Breadcrumbs"><ul>
            <li><a href="/release-notes/">Home</a></li>
            <li><span>Product release notes</span></li>
            <li><span>Snow Integration Manager</span></li>
            <li><span>Snow Integration Manager 6</span></li>
          </ul></nav>
          <header><h1>Snow Integration Manager 6.4</h1></header>
          <p>Released &amp; ready.</p><ul><li>Fixed SIM-1234</li><li>New connector</li></ul>
          <button>Copy</button>
          <footer><a href="/release-notes/tags/">release notes</a></footer>
        </article></main></body></html>
        """;

    [Fact]
    public void ParseSitemap_KeepsOnlySameHostHttpsPagesUnderThePrefix()
    {
        var xml = Sitemap(
            "https://docs.flexera.com/release-notes/on-premises/",                                      // the intro page itself
            "https://docs.flexera.com/release-notes/on-premises/snow-atlas/package-builder-2024/",
            "https://docs.flexera.com/release-notes/on-premises/risk-monitor/risk-monitor-2/#fixes",    // fragment dropped
            "https://docs.flexera.com/release-notes/tags/",                                             // outside the prefix
            "http://docs.flexera.com/release-notes/on-premises/x/y/",                                   // not https
            "https://evil.example/release-notes/on-premises/x/y/",                                      // another host
            "https://user:pw@docs.flexera.com/release-notes/on-premises/x/z/",                          // user info
            "https://docs.flexera.com:8443/release-notes/on-premises/x/w/",                             // another port
            "https://docs.flexera.com/release-notes/on-premises/snow-atlas/package-builder-2024/");     // duplicate

        var urls = FlexeraDocsConnectorAdapter.ParseSitemap(xml, new Uri(Base), "/release-notes/on-premises/");

        Assert.Equal(
        [
            "https://docs.flexera.com/release-notes/on-premises/risk-monitor/risk-monitor-2/",
            "https://docs.flexera.com/release-notes/on-premises/snow-atlas/package-builder-2024/",
        ], urls);
    }

    [Fact]
    public void ParseSitemap_RefusesADtd()
    {
        const string xml = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><urlset><url><loc>&e;</loc></url></urlset>";
        Assert.Throws<System.Xml.XmlException>(() =>
            FlexeraDocsConnectorAdapter.ParseSitemap(xml, new Uri(Base), "/release-notes/on-premises/"));
    }

    [Fact]
    public void Page_Parse_TakesProductTitleAndTextAndDropsNavigation()
    {
        var page = FlexeraReleaseNotePage.Parse(
            "https://docs.flexera.com/release-notes/on-premises/snow-integration-manager/snow-integration-manager-6/",
            "/release-notes/on-premises/",
            PageHtml);

        Assert.Equal("snow-integration-manager", page.ProductSlug);
        Assert.Equal("Snow Integration Manager", page.ProductName);
        Assert.Equal("snow-integration-manager-6", page.PageSlug);
        Assert.Equal("Snow Integration Manager 6.4", page.Title);
        Assert.Contains("Released & ready.", page.ContentText);
        Assert.Contains("Fixed SIM-1234", page.ContentText);
        Assert.DoesNotContain("Top nav", page.ContentText);
        Assert.DoesNotContain("Product release notes", page.ContentText);
        Assert.DoesNotContain("Copy", page.ContentText);
        Assert.DoesNotContain("<script", page.ContentHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<footer", page.ContentHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(64, page.ContentSha256.Length);
    }

    [Fact]
    public void Page_Hash_IgnoresMarkupOnlyChanges()
    {
        const string url = "https://docs.flexera.com/release-notes/on-premises/a/b/";
        var one = FlexeraReleaseNotePage.Parse(url, "/release-notes/on-premises/", "<article><p class=\"x1\">Fix 1</p></article>");
        var two = FlexeraReleaseNotePage.Parse(url, "/release-notes/on-premises/", "<article><p class=\"y2\">Fix 1</p></article>");
        var three = FlexeraReleaseNotePage.Parse(url, "/release-notes/on-premises/", "<article><p>Fix 2</p></article>");

        Assert.Equal(one.ContentSha256, two.ContentSha256);
        Assert.NotEqual(one.ContentSha256, three.ContentSha256);
        Assert.Equal("A", one.ProductName);
    }

    [Fact]
    public void Settings_FallBackToSafeValues()
    {
        var s = FlexeraDocsSettings.Read("""{"pathPrefix":"//evil/","sitemapPath":"/../x","batchSize":5000,"delayMs":0,"sweepHours":0}""");
        Assert.Equal(FlexeraDocsSettings.DefaultPathPrefix, s.PathPrefix);
        Assert.Equal(FlexeraDocsSettings.DefaultSitemapPath, s.SitemapPath);
        Assert.Equal(100, s.BatchSize);
        Assert.Equal(250, s.DelayMs);
        Assert.Equal(1, s.SweepHours);

        var d = FlexeraDocsSettings.Read("not json");
        Assert.Equal(30, d.BatchSize);
        Assert.Equal(500, d.DelayMs);
        Assert.Equal(24, d.SweepHours);

        Assert.Equal("/release-notes/cloud/", FlexeraDocsSettings.Read("""{"pathPrefix":"/release-notes/cloud"}""").PathPrefix);
    }

    [Fact]
    public async Task Poll_ReadsInBatches_ThenWaitsForTheNextSweep()
    {
        var pages = Enumerable.Range(1, 5)
            .Select(i => $"https://docs.flexera.com/release-notes/on-premises/product-{i}/page-{i}/")
            .ToArray();
        var requested = new List<string>();
        var handler = new Handler(req =>
        {
            var url = req.RequestUri!.ToString();
            requested.Add(url);
            Assert.Contains(req.Headers.UserAgent.ToString(), FlexeraDocsConnectorAdapter.UserAgent);
            Assert.Null(req.Headers.Authorization);
            if (req.RequestUri.AbsolutePath == "/release-notes/sitemap.xml")
            {
                return Text(Sitemap(pages), "application/xml");
            }
            return pages.Contains(url) ? Text($"<article><h1>{url}</h1><p>body</p></article>", "text/html") : new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var clock = new FakeClock(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));
        var delays = new List<TimeSpan>();
        var adapter = new FlexeraDocsConnectorAdapter(Validator(), new Factory(handler), clock, (d, _) => { delays.Add(d); return Task.CompletedTask; });
        var ctx = Context("""{"batchSize":2,"delayMs":400}""");

        var first = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes"));
        Assert.True(first.Succeeded, first.Message);
        Assert.Equal([pages[0], pages[1]], first.Records.Select(r => r.ExternalId));
        Assert.All(delays, d => Assert.Equal(TimeSpan.FromMilliseconds(400), d));

        var second = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes", Watermark: first.NextWatermark));
        var third = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes", Watermark: second.NextWatermark));
        Assert.Equal([pages[2], pages[3]], second.Records.Select(r => r.ExternalId));
        Assert.Equal([pages[4]], third.Records.Select(r => r.ExternalId));
        using (var wm = JsonDocument.Parse(third.NextWatermark!))
        {
            Assert.True(wm.RootElement.GetProperty("done").GetBoolean());
        }

        // Within the day nothing is fetched at all.
        requested.Clear();
        clock.Advance(TimeSpan.FromHours(23));
        var idle = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes", Watermark: third.NextWatermark));
        Assert.True(idle.Succeeded);
        Assert.Empty(idle.Records);
        Assert.Empty(requested);
        Assert.Equal(third.NextWatermark, idle.NextWatermark);

        // A day after the sweep began, a new sweep starts from the first page.
        clock.Advance(TimeSpan.FromHours(2));
        var again = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes", Watermark: idle.NextWatermark));
        Assert.Equal([pages[0], pages[1]], again.Records.Select(r => r.ExternalId));

        using var payload = JsonDocument.Parse(again.Records[0].PayloadJson);
        Assert.Equal("product-1", payload.RootElement.GetProperty("productSlug").GetString());
        Assert.Equal("page-1", payload.RootElement.GetProperty("pageSlug").GetString());
    }

    [Fact]
    public async Task Poll_OnAPageError_KeepsWhatWasReadAndResumesThere()
    {
        var pages = new[]
        {
            "https://docs.flexera.com/release-notes/on-premises/p/a/",
            "https://docs.flexera.com/release-notes/on-premises/p/b/",
            "https://docs.flexera.com/release-notes/on-premises/p/c/",
        };
        var failB = true;
        var handler = new Handler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (req.RequestUri.AbsolutePath.EndsWith("sitemap.xml", StringComparison.Ordinal)) return Text(Sitemap(pages), "application/xml");
            if (url == pages[1] && failB) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return Text("<article><p>ok</p></article>", "text/html");
        });

        var adapter = new FlexeraDocsConnectorAdapter(Validator(), new Factory(handler), new FakeClock(DateTimeOffset.UtcNow), (_, _) => Task.CompletedTask);
        var ctx = Context(null);

        var failed = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes"));
        Assert.False(failed.Succeeded);
        Assert.Equal(503, failed.HttpStatusCode);
        Assert.Equal([pages[0]], failed.Records.Select(r => r.ExternalId));

        failB = false;
        var resumed = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("release_notes", Watermark: failed.NextWatermark));
        Assert.True(resumed.Succeeded);
        Assert.Equal([pages[1], pages[2]], resumed.Records.Select(r => r.ExternalId));
    }

    [Fact]
    public async Task Poll_FailsWhenTheSitemapListsNothing_AndTestReportsThePageCount()
    {
        var empty = true;
        var handler = new Handler(_ => Text(empty
            ? Sitemap("https://docs.flexera.com/release-notes/tags/")
            : Sitemap("https://docs.flexera.com/release-notes/on-premises/p/a/"), "application/xml"));
        var adapter = new FlexeraDocsConnectorAdapter(Validator(), new Factory(handler), new FakeClock(DateTimeOffset.UtcNow), (_, _) => Task.CompletedTask);

        var poll = await adapter.PollDatasetAsync(Context(null), new ConnectorPollRequest("release_notes", Watermark: "keep-me"));
        Assert.False(poll.Succeeded);
        Assert.Equal("keep-me", poll.NextWatermark);

        Assert.False((await adapter.TestConnectionAsync(Context(null))).Succeeded);
        empty = false;
        var test = await adapter.TestConnectionAsync(Context(null));
        Assert.True(test.Succeeded);
        Assert.Contains("1 release notes page", test.Message);
    }

    [Fact]
    public async Task Poll_RefusesAPlainHttpBaseUrlAndUnknownDatasets()
    {
        var adapter = new FlexeraDocsConnectorAdapter(Validator(), new Factory(new Handler(_ => throw new InvalidOperationException("no call expected"))));
        var http = Context(null) with { BaseUrl = "http://docs.flexera.com" };
        Assert.False((await adapter.PollDatasetAsync(http, new ConnectorPollRequest("release_notes"))).Succeeded);
        Assert.False((await adapter.PollDatasetAsync(Context(null), new ConnectorPollRequest("cases"))).Succeeded);
    }

    [Fact]
    public async Task Poll_BlocksAPrivateAddress()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        var validator = new OutboundUrlValidator(new PrivateDns(), cfg);
        var adapter = new FlexeraDocsConnectorAdapter(validator, new Factory(new Handler(_ => throw new InvalidOperationException("no call expected"))));
        var res = await adapter.PollDatasetAsync(Context(null), new ConnectorPollRequest("release_notes"));
        Assert.False(res.Succeeded);
        Assert.True(res.BlockedBySsrf);
    }

    private static ConnectorConnectionContext Context(string? metadataJson)
        => new(Guid.NewGuid(), "FlexeraDocs", Base, "None", null, null, metadataJson);

    private static OutboundUrlValidator Validator()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        return new OutboundUrlValidator(new PublicDns(), cfg);
    }

    private static HttpResponseMessage Text(string body, string mediaType)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class PublicDns : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("198.51.100.25") });
    }

    private sealed class PrivateDns : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("10.0.0.5") });
    }

    private sealed class Factory(Handler handler) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
            => new(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
