using SamSyncOrbit.SharedData.ReleaseNotes;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

/// <summary>The page reader behind the Send to Sync button on docs.flexera.com.</summary>
public sealed class FlexeraReleaseNotePageTests
{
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
}
