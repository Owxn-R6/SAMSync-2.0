using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

/// <summary>
/// Settings for the release notes run (<c>release-notes</c> argument), all from environment variables.
/// No sign-in: docs.flexera.com is public and its robots.txt allows crawlers on /release-notes/.
/// </summary>
public sealed record ReleaseNotesSettings(
    Uri DocsUrl,
    string PathPrefix,
    string SitemapPath,
    Uri EngineUrl,
    string? InternalKey,
    Guid? ConnectionId,
    TimeSpan Delay,
    int MaxPages,
    TimeSpan Timeout,
    string? DebugDir)
{
    public const string DefaultDocsUrl = "https://docs.flexera.com";

    /// <summary>Added to the browser's own user agent so Flexera can see who is reading. Never disguised as a person.</summary>
    public const string UserAgentTag = "SAMSync-ReleaseNotesSync/1.0 (daily release notes reader)";

    public static (ReleaseNotesSettings? Settings, string? Error) FromEnvironment(Func<string, string?> env)
    {
        var engine = env("AUTO_ENGINE_URL")?.Trim();
        if (!Uri.TryCreate(engine, UriKind.Absolute, out var engineUrl) ||
            (engineUrl.Scheme != Uri.UriSchemeHttps && engineUrl.Scheme != Uri.UriSchemeHttp))
        {
            return (null, "AUTO_ENGINE_URL must be the automation engine's address.");
        }

        var docsRaw = env("FLEXERA_DOCS_URL")?.Trim();
        if (string.IsNullOrEmpty(docsRaw)) docsRaw = DefaultDocsUrl;
        if (!Uri.TryCreate(docsRaw, UriKind.Absolute, out var docsUrl) || docsUrl.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(docsUrl.UserInfo) || docsUrl.AbsolutePath != "/")
        {
            return (null, "FLEXERA_DOCS_URL must be an https site root, such as https://docs.flexera.com.");
        }

        // Reuse the connector's own path rules, so a bad value falls back to the defaults.
        var paths = FlexeraDocsSettings.Read(System.Text.Json.JsonSerializer.Serialize(new
        {
            pathPrefix = env("FLEXERA_DOCS_PATH_PREFIX"),
            sitemapPath = env("FLEXERA_DOCS_SITEMAP_PATH"),
        }));

        Guid? connectionId = Guid.TryParse(env("FLEXERA_CONNECTION_ID"), out var id) ? id : null;
        var delaySeconds = int.TryParse(env("FLEXERA_DOCS_DELAY_SECONDS"), out var d) ? Math.Clamp(d, 2, 60) : 4;
        var maxPages = int.TryParse(env("FLEXERA_DOCS_MAX_PAGES"), out var m) ? Math.Clamp(m, 1, 1000) : 300;
        var timeoutMinutes = int.TryParse(env("FLEXERA_TIMEOUT_MINUTES"), out var t) ? Math.Clamp(t, 2, 55) : 40;
        var key = env("INTERNAL_SERVICE_KEY")?.Trim();
        var debugDir = env("FLEXERA_DEBUG_DIR")?.Trim();

        return (new ReleaseNotesSettings(
            new Uri(docsUrl.GetLeftPart(UriPartial.Authority)),
            paths.PathPrefix,
            paths.SitemapPath,
            engineUrl,
            string.IsNullOrEmpty(key) ? null : key,
            connectionId,
            TimeSpan.FromSeconds(delaySeconds),
            maxPages,
            TimeSpan.FromMinutes(timeoutMinutes),
            string.IsNullOrEmpty(debugDir) ? null : debugDir), null);
    }

    public Uri SitemapUrl => new(DocsUrl, SitemapPath);
    public Uri LandingUrl => new(DocsUrl, PathPrefix);
}
