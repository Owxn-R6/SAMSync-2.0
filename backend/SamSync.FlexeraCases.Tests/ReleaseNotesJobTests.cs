using SamSyncOrbit.SharedData.ReleaseNotes;
using System.Text.Json;
using Microsoft.Playwright;
using SamSyncOrbit.Connectors.Adapters;
using Xunit;

namespace SamSync.FlexeraCases.Tests;

public sealed class ReleaseNotesJobTests
{
    private static Func<string, string?> Env(Dictionary<string, string?> values)
        => name => values.TryGetValue(name, out var v) ? v : null;

    private static Dictionary<string, string?> Good() => new()
    {
        ["AUTO_ENGINE_URL"] = "https://ca-auto-engine-dev.internal.example",
        ["INTERNAL_SERVICE_KEY"] = "k",
    };

    [Fact]
    public void Settings_NeedNoSignIn_AndDefaultToAPoliteDailyRead()
    {
        var (s, err) = ReleaseNotesSettings.FromEnvironment(Env(Good()));
        Assert.Null(err);
        Assert.Equal("https://docs.flexera.com/release-notes/sitemap.xml", s!.SitemapUrl.ToString());
        Assert.Equal("https://docs.flexera.com/release-notes/on-premises/", s.LandingUrl.ToString());
        Assert.Equal(TimeSpan.FromSeconds(4), s.Delay);

        var fast = Good();
        fast["FLEXERA_DOCS_DELAY_SECONDS"] = "0";
        Assert.Equal(TimeSpan.FromSeconds(2), ReleaseNotesSettings.FromEnvironment(Env(fast)).Settings!.Delay);
    }

    [Fact]
    public void Settings_RefuseAnythingButAnHttpsSiteRoot()
    {
        foreach (var bad in new[] { "http://docs.flexera.com", "https://docs.flexera.com/release-notes/", "https://u:p@docs.flexera.com", "nope" })
        {
            var env = Good();
            env["FLEXERA_DOCS_URL"] = bad;
            Assert.Null(ReleaseNotesSettings.FromEnvironment(Env(env)).Settings);
        }

        var badPath = Good();
        badPath["FLEXERA_DOCS_PATH_PREFIX"] = "//evil.example/";
        Assert.Equal(FlexeraDocsSettings.DefaultPathPrefix, ReleaseNotesSettings.FromEnvironment(Env(badPath)).Settings!.PathPrefix);
    }

    [Fact]
    public void Refusals_AndChallengePages_AreRecognised()
    {
        Assert.True(ReleaseNotesCollector.IsRefusal(403));
        Assert.True(ReleaseNotesCollector.IsRefusal(202));
        Assert.True(ReleaseNotesCollector.IsRefusal(429));
        Assert.False(ReleaseNotesCollector.IsRefusal(200));
        Assert.False(ReleaseNotesCollector.LooksLikeDocPage("<html><body><script>challenge()</script></body></html>"));
        Assert.True(ReleaseNotesCollector.LooksLikeDocPage("<html><main><article><h1>x</h1></article></main></html>"));
    }

    // Issue #466: a blocked run tells people to use Send to Sync, since retrying won't get past Flexera's firewall
    [Fact]
    public void Blocked_PointsPeopleToSendToSync()
    {
        var result = ReleaseNotesCollector.Blocked("Flexera's site refused the release notes reader (HTTP 202). Stopped for today.", 0, 0);
        Assert.True(result.Blocked);
        Assert.False(result.Succeeded);
        Assert.StartsWith("Flexera's site refused", result.Message);
        Assert.Contains("Send to Sync", result.Message);
    }

    [Fact]
    public void Payload_StaysUnderTheEngineLimit_AndKeepsTheFullTextHash()
    {
        var big = new string('x', 600_000);
        var note = new FlexeraReleaseNotePage("https://docs.flexera.com/a/", "p", "P", "a", "A", big, "<p>" + big + "</p>", "hash-of-full-text");
        var json = ReleaseNotesCollector.ToPayload(note);
        Assert.True(json.Length <= ReleaseNotesCollector.MaxPayloadChars);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("hash-of-full-text", doc.RootElement.GetProperty("contentSha256").GetString());
        Assert.Equal("", doc.RootElement.GetProperty("contentHtml").GetString());

        var small = note with { ContentText = "short", ContentHtml = "<p>short</p>" };
        Assert.Contains("<p>short</p>", JsonDocument.Parse(ReleaseNotesCollector.ToPayload(small)).RootElement.GetProperty("contentHtml").GetString());
    }

    [Fact]
    public void EngineRequest_TargetsTheReleaseNotesDataset()
    {
        var s = ReleaseNotesSettings.FromEnvironment(Env(Good())).Settings!;
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(ReleaseNotesJob.Request(s, true, "ok", [new PushedRecord("https://docs.flexera.com/a/", "{}", null)])));
        Assert.Equal("FlexeraDocs", doc.RootElement.GetProperty("platformType").GetString());
        Assert.Equal("release_notes", doc.RootElement.GetProperty("datasetKey").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("records").GetArrayLength());
    }

    private static string? Chromium()
    {
        var path = Environment.GetEnvironmentVariable("FLEXERA_TEST_CHROMIUM");
        return string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : path;
    }

    /// <summary>Drives the real browser against a fake docs site (answered locally). Runs only where FLEXERA_TEST_CHROMIUM is set.</summary>
    [Fact]
    public async Task Collector_ReadsEveryListedPage_InBatches_WithItsOwnNameOnTheRequests()
    {
        var chromium = Chromium();
        if (chromium is null) return;

        var site = new FakeDocsSite(pages: 12);
        var settings = ReleaseNotesSettings.FromEnvironment(Env(Good())).Settings!;
        var batches = new List<ReleaseNotesBatch>();

        var result = await new ReleaseNotesCollector(settings, chromium, site.ServeAsync, (_, _) => Task.CompletedTask)
            .CollectAsync(b => { batches.Add(b); return Task.CompletedTask; }, CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(12, result.PagesRead);
        Assert.Equal([10, 2], batches.Select(b => b.Records.Count));
        Assert.DoesNotContain(batches.SelectMany(b => b.Records), r => r.ExternalId.Contains("evil", StringComparison.Ordinal));
        Assert.All(site.UserAgents, ua => Assert.Contains("SAMSync-ReleaseNotesSync", ua));

        using var first = JsonDocument.Parse(batches[0].Records[0].PayloadJson);
        Assert.Equal("Snow License Manager", first.RootElement.GetProperty("productName").GetString());
    }

    [Fact]
    public async Task Collector_StopsAtTheFirstRefusal_AndKeepsWhatItRead()
    {
        var chromium = Chromium();
        if (chromium is null) return;

        var site = new FakeDocsSite(pages: 12) { RefuseAfter = 3 };
        var settings = ReleaseNotesSettings.FromEnvironment(Env(Good())).Settings!;
        var batches = new List<ReleaseNotesBatch>();

        var result = await new ReleaseNotesCollector(settings, chromium, site.ServeAsync, (_, _) => Task.CompletedTask)
            .CollectAsync(b => { batches.Add(b); return Task.CompletedTask; }, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.True(result.Blocked);
        Assert.Equal(3, result.PagesRead);
        Assert.Equal(3, batches.Sum(b => b.Records.Count));
        Assert.Equal(4, site.PageRequests); // the refused page, and nothing after it
    }


    // Issue #431: the live site answered 202 (a bot check that reloads the page itself) and the reader gave up before the reload
    [Fact]
    public async Task Collector_WaitsOutABotCheckThatReloadsThePage()
    {
        var chromium = Chromium();
        if (chromium is null) return;

        var site = new FakeDocsSite(pages: 2) { ChallengeFirst = true };
        var settings = ReleaseNotesSettings.FromEnvironment(Env(Good())).Settings!;

        var result = await new ReleaseNotesCollector(settings, chromium, site.ServeAsync, (_, _) => Task.CompletedTask)
            .CollectAsync(_ => Task.CompletedTask, CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(2, result.PagesRead);
    }
}

/// <summary>A fake docs.flexera.com: a landing page, a sitemap (with one off-site address that must be ignored) and release notes pages.</summary>
internal sealed class FakeDocsSite(int pages)
{
    public int? RefuseAfter { get; init; }
    /// <summary>The landing page first answers 202 with a script that sets a cookie after a quiet spell and reloads, like a bot check.</summary>
    public bool ChallengeFirst { get; init; }
    public int PageRequests { get; private set; }
    public List<string> UserAgents { get; } = [];

    public Task ServeAsync(IBrowserContext context)
        => context.RouteAsync("**/*", async route =>
        {
            var req = route.Request;
            var uri = new Uri(req.Url);
            if (uri.Host != "docs.flexera.com")
            {
                await route.AbortAsync();
                return;
            }

            lock (UserAgents) UserAgents.Add(req.Headers.TryGetValue("user-agent", out var ua) ? ua : "");

            if (uri.AbsolutePath == "/release-notes/sitemap.xml")
            {
                var locs = string.Join("", Enumerable.Range(1, pages).Select(i =>
                    $"<url><loc>https://docs.flexera.com/release-notes/on-premises/snow-license-manager/snow-license-manager-{i}/</loc></url>"));
                await route.FulfillAsync(new()
                {
                    Status = 200,
                    ContentType = "application/xml",
                    Body = $"""<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">{locs}<url><loc>https://evil.example/release-notes/on-premises/x/y/</loc></url></urlset>""",
                });
                return;
            }

            if (uri.AbsolutePath == "/release-notes/on-premises/")
            {
                if (ChallengeFirst && !(req.Headers.TryGetValue("cookie", out var cookie) && cookie.Contains("passed=1", StringComparison.Ordinal)))
                {
                    await route.FulfillAsync(new() { Status = 202, ContentType = "text/html", Body = "<html><body><script>setTimeout(() => { document.cookie = 'passed=1; path=/'; location.reload(); }, 1500);</script></body></html>" });
                    return;
                }

                await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = "<html><body><main><article><h1>Product release notes</h1></article></main></body></html>" });
                return;
            }

            if (uri.AbsolutePath.StartsWith("/release-notes/on-premises/snow-license-manager/", StringComparison.Ordinal))
            {
                PageRequests++;
                if (RefuseAfter is int limit && PageRequests > limit)
                {
                    await route.FulfillAsync(new() { Status = 403, ContentType = "text/html", Body = "<html><body>Request blocked</body></html>" });
                    return;
                }

                var slug = uri.AbsolutePath.TrimEnd('/').Split('/')[^1];
                await route.FulfillAsync(new()
                {
                    Status = 200,
                    ContentType = "text/html",
                    Body = $"""
                        <html><body><main><article>
                        <nav aria-label="Breadcrumbs"><ul><li>Home</li><li>Snow License Manager</li><li>{slug}</li></ul></nav>
                        <h1>{slug}</h1><h2>26.4.0</h2><p>Release date: 2026-11-25</p>
                        </article></main></body></html>
                        """,
                });
                return;
            }

            await route.FulfillAsync(new() { Status = 404, Body = "" });
        });
}
