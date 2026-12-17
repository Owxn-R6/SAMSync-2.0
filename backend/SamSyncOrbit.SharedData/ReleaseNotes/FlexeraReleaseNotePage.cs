using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SamSyncOrbit.SharedData.ReleaseNotes;

// Lives in SharedData so both the FlexeraDocs connector (automation engine, release notes job) and SAMSync.Api
// (the docs.flexera.com Sync button) read a page the same way. SAMSync.Api must not reference the connectors.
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
    public const int MaxTextChars = 1_000_000;
    public const int MaxHtmlChars = 2_000_000;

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
        if (text.Length > MaxTextChars) text = text[..MaxTextChars];
        if (content.Length > MaxHtmlChars) content = content[..MaxHtmlChars];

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
