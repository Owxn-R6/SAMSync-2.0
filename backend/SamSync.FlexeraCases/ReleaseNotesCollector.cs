using SamSyncOrbit.SharedData.ReleaseNotes;
using System.Text.Json;
using System.Xml;
using Microsoft.Playwright;
using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

public sealed record ReleaseNotesBatch(IReadOnlyList<PushedRecord> Records);

/// <summary>How a release notes run ended. Blocked means Flexera's site refused us and the run stopped for the day.</summary>
public sealed record ReleaseNotesResult(bool Succeeded, bool Blocked, string Message, int PagesListed, int PagesRead);

/// <summary>
/// Reads Flexera's public release notes (docs.flexera.com) once a day with an ordinary headless Chromium, because the
/// site only serves visitors that run its scripts. robots.txt allows crawlers on /release-notes/.
///
/// It is deliberately polite and honest:
/// - one browser, one page at a time, a pause of several seconds between pages, once a day;
/// - the browser's own user agent with our name added, never one dressed up as a person, and no stealth tricks;
/// - each page is fetched from inside the site (one request per page, no images or scripts reloaded);
/// - the first refusal (403, 429, a challenge that doesn't clear) stops the run for the day. It never retries around it.
/// Only addresses from the site's own sitemap, on the same host and under the path prefix, are read.
/// </summary>
public sealed class ReleaseNotesCollector(
    ReleaseNotesSettings settings,
    string? executablePath = null,
    Func<IBrowserContext, Task>? configureContext = null,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    public const int BatchSize = 10;
    internal const int ChallengeWaitMs = 20_000;
    internal const int MaxPayloadChars = 240_000;
    private const int MaxBodyChars = 8_000_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? ((d, ct) => Task.Delay(d, ct));

    private sealed record Fetched(int Status, string Url, string Text);

    public async Task<ReleaseNotesResult> CollectAsync(Func<ReleaseNotesBatch, Task> sendBatch, CancellationToken ct)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, ExecutablePath = executablePath });

        // The browser's real user agent, with our name on the end.
        string userAgent;
        await using (var probe = await browser.NewContextAsync())
        {
            var p = await probe.NewPageAsync();
            userAgent = $"{await p.EvaluateAsync<string>("() => navigator.userAgent")} {ReleaseNotesSettings.UserAgentTag}";
        }

        await using var context = await browser.NewContextAsync(new()
        {
            Locale = "en-GB",
            UserAgent = userAgent,
            ViewportSize = new() { Width = 1440, Height = 1000 },
        });
        if (configureContext is not null)
        {
            await configureContext(context); // tests only: serve a fake site
        }
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(60_000);

        try
        {
            // 1. Open the release notes home page like any visitor.
            var landing = await page.GotoAsync(settings.LandingUrl.ToString(), new() { WaitUntil = WaitUntilState.Load });
            await QuietAsync(page);
            if (!IsDocsHost(page.Url))
            {
                return new ReleaseNotesResult(false, false, $"The release notes page moved to another site ({Host(page.Url)}), so nothing was read.", 0, 0);
            }
            if (landing is not null && IsRefusal(landing.Status) && !await HasDocContentAsync(page))
            {
                await SaveDebugAsync(page, "landing");
                return Blocked($"Flexera's site refused the release notes reader (HTTP {landing.Status}). Stopped for today.", 0, 0);
            }

            // 2. The sitemap, read from inside the page.
            await _delay(settings.Delay, ct);
            var sitemap = await FetchAsync(page, settings.SitemapUrl.ToString());
            if (IsRefusal(sitemap.Status))
            {
                await SaveDebugAsync(page, "sitemap");
                return Blocked($"Flexera's site refused the sitemap (HTTP {sitemap.Status}). Stopped for today.", 0, 0);
            }
            if (sitemap.Status != 200)
            {
                return new ReleaseNotesResult(false, false, $"The sitemap answered HTTP {sitemap.Status}.", 0, 0);
            }

            IReadOnlyList<string> urls;
            try
            {
                urls = FlexeraDocsConnectorAdapter.ParseSitemap(sitemap.Text, settings.DocsUrl, settings.PathPrefix);
            }
            catch (XmlException)
            {
                await SaveDebugAsync(page, "sitemap");
                return Blocked("The sitemap came back as something other than XML, which usually means Flexera's site challenged the reader. Stopped for today.", 0, 0);
            }
            if (urls.Count == 0)
            {
                return new ReleaseNotesResult(false, false, $"The sitemap lists no pages under {settings.PathPrefix}.", 0, 0);
            }
            if (urls.Count > settings.MaxPages)
            {
                urls = urls.Take(settings.MaxPages).ToList();
            }

            // 3. Each page in turn, with a pause, stopping at the first refusal.
            var batch = new List<PushedRecord>(BatchSize);
            var read = 0;
            for (var i = 0; i < urls.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                await _delay(settings.Delay, ct);

                var fetched = await FetchAsync(page, urls[i]);
                if (fetched.Status == 404)
                {
                    continue; // listed but gone
                }
                if (IsRefusal(fetched.Status) || fetched.Status != 200 || !LooksLikeDocPage(fetched.Text))
                {
                    if (batch.Count > 0) await sendBatch(new ReleaseNotesBatch(batch.ToList()));
                    await SaveDebugAsync(page, "page");
                    var why = fetched.Status == 200 ? "a page without release notes in it (likely a challenge)" : $"HTTP {fetched.Status}";
                    return Blocked($"Flexera's site stopped serving pages after {read} of {urls.Count} ({why}). Stopped for today; the pages read are saved.", urls.Count, read);
                }

                var note = FlexeraReleaseNotePage.Parse(urls[i], settings.PathPrefix, fetched.Text);
                batch.Add(new PushedRecord(urls[i], ToPayload(note), null));
                read++;

                if (batch.Count >= BatchSize)
                {
                    await sendBatch(new ReleaseNotesBatch(batch.ToList()));
                    batch.Clear();
                }
            }

            if (batch.Count > 0) await sendBatch(new ReleaseNotesBatch(batch.ToList()));
            return new ReleaseNotesResult(true, false, $"Read {read} of {urls.Count} release notes page(s).", urls.Count, read);
        }
        catch (TimeoutException ex)
        {
            await SaveDebugAsync(page, "timeout");
            return new ReleaseNotesResult(false, false, $"docs.flexera.com timed out: {ex.Message}", 0, 0);
        }
        catch (PlaywrightException ex)
        {
            await SaveDebugAsync(page, "error");
            return new ReleaseNotesResult(false, false, $"The browser failed: {ex.Message}", 0, 0);
        }
    }

    // Issue #466: Flexera's firewall blocks headless browsers on purpose, so the Connections tab says what to do instead.
    internal const string BlockedAdvice = " Flexera's firewall blocks automated readers, so for now add release notes with the Send to Sync button on a docs.flexera.com page.";

    internal static ReleaseNotesResult Blocked(string message, int listed, int read) => new(false, true, message + BlockedAdvice, listed, read);

    internal static bool IsRefusal(int status) => status is 202 or 401 or 403 or 405 or 429 or 503;

    internal static bool LooksLikeDocPage(string html)
        => html.Contains("<article", StringComparison.OrdinalIgnoreCase) || html.Contains("<main", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The page as the engine stores it. A record may be at most 256 KB, so very long pages drop their HTML copy
    /// and then trim their text. The hash is always over the full text, so change detection still works.
    /// </summary>
    internal static string ToPayload(FlexeraReleaseNotePage note)
    {
        var json = JsonSerializer.Serialize(note, Json);
        if (json.Length <= MaxPayloadChars) return json;

        note = note with { ContentHtml = string.Empty };
        json = JsonSerializer.Serialize(note, Json);
        var text = note.ContentText;
        while (json.Length > MaxPayloadChars && text.Length > 0)
        {
            text = text[..(text.Length * 3 / 4)];
            json = JsonSerializer.Serialize(note with { ContentText = text }, Json);
        }
        return json;
    }

    private bool IsDocsHost(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
           string.Equals(u.Host, settings.DocsUrl.Host, StringComparison.OrdinalIgnoreCase);

    private static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "unknown";

    private static async Task QuietAsync(IPage page)
    {
        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 30_000 });
        }
        catch (TimeoutException)
        {
            // A page that keeps a connection open never goes idle; what loaded is enough.
        }
    }

    /// <summary>
    /// A bot check answers 202 with a script that works for a few seconds and then reloads the page by itself. That quiet
    /// spell looks like "network idle", so the page is given time to arrive instead of being judged on the challenge alone.
    /// </summary>
    private static async Task<bool> HasDocContentAsync(IPage page)
    {
        try
        {
            await page.Locator("article, main").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = ChallengeWaitMs });
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>One same-site request from inside the page, so it carries the visit's cookies. Returns the status and the body.</summary>
    private async Task<Fetched> FetchAsync(IPage page, string url)
    {
        if (!IsDocsHost(url))
        {
            return new Fetched(0, url, string.Empty);
        }

        var result = await page.EvaluateAsync<JsonElement>(
            """
            async ([u, max]) => {
              const r = await fetch(u, { credentials: 'same-origin', redirect: 'follow' });
              let t = await r.text();
              if (t.length > max) t = t.slice(0, max);
              return { status: r.status, url: r.url, text: t };
            }
            """,
            new object[] { url, MaxBodyChars });

        var finalUrl = result.GetProperty("url").GetString() ?? url;
        if (!IsDocsHost(finalUrl))
        {
            return new Fetched(0, finalUrl, string.Empty);
        }
        return new Fetched(result.GetProperty("status").GetInt32(), finalUrl, result.GetProperty("text").GetString() ?? string.Empty);
    }

    /// <summary>Only when FLEXERA_DEBUG_DIR is set (dev). The pages are public, so this holds nothing private.</summary>
    private async Task SaveDebugAsync(IPage page, string label)
    {
        if (settings.DebugDir is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(settings.DebugDir);
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
            await page.ScreenshotAsync(new() { Path = Path.Combine(settings.DebugDir, $"{stamp}-release-notes-{label}.png"), FullPage = true });
            await File.WriteAllTextAsync(Path.Combine(settings.DebugDir, $"{stamp}-release-notes-{label}.html"), await page.ContentAsync());
        }
        catch (Exception ex) when (ex is PlaywrightException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't save debug files: {ex.GetType().Name}");
        }
    }
}
