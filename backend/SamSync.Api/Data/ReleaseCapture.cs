namespace SamSync.Api.Data;

/// <summary>
/// Checks a page sent by the docs.flexera.com Sync button before SAMSync reads it. Only Flexera's own release notes
/// pages are accepted, and the URL is stored without its query or fragment, the way the FlexeraDocs sitemap lists it.
/// </summary>
public static class ReleaseCapture
{
    public const string DocsHost = "docs.flexera.com";
    public const string ReleaseNotesPrefix = "/release-notes/";
    public const string OnPremisesPrefix = "/release-notes/on-premises/";
    public const int MaxHtmlChars = 3_000_000;

    /// <summary>Returns the clean page URL and the path prefix to read the product from, or why the page is refused.</summary>
    public static (string? Url, string? Prefix, string? Error) Check(string? url, string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return (null, null, "The page sent no content.");
        }
        if (html.Length > MaxHtmlChars)
        {
            return (null, null, "The page is too large to read.");
        }
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return (null, null, "The page address is missing or not valid.");
        }
        if (uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, DocsHost, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return (null, null, "Only release notes pages on https://docs.flexera.com can be synced.");
        }

        var path = uri.AbsolutePath;
        if (!path.StartsWith(ReleaseNotesPrefix, StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal) ||
            path.Contains("//", StringComparison.Ordinal))
        {
            return (null, null, "Only release notes pages (docs.flexera.com/release-notes/...) can be synced.");
        }

        if (!path.EndsWith('/')) path += "/";
        if (path == ReleaseNotesPrefix || path == OnPremisesPrefix)
        {
            return (null, null, "Open a product's release notes page, not the list of products.");
        }

        var prefix = path.StartsWith(OnPremisesPrefix, StringComparison.Ordinal) ? OnPremisesPrefix : ReleaseNotesPrefix;
        return ($"https://{DocsHost}{path}", prefix, null);
    }
}
