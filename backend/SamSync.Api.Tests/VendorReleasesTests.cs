using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.ReleaseNotes;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// The docs.flexera.com Sync button: a person sends a release notes page from their own browser, SAMSync reads the
/// versions off it and Home shows each product's newest one. Only Flexera's release notes pages are accepted.
/// </summary>
public sealed class VendorReleasesTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SimUrl = "https://docs.flexera.com/release-notes/on-premises/snow-integration-manager/snow-integration-manager-6/";

    // Shaped like a Docusaurus page as the browser holds it: breadcrumbs, version headings with a hidden "#" link
    // (a zero-width space), then "Release date:".
    private static string Page(string product, string page, params (string Version, string Date)[] releases) =>
        $"""
        <html><head><title>{page} | Flexera</title></head><body><main><article>
          <nav aria-label="Breadcrumbs"><ul><li><a href="/release-notes/">Home</a></li><li><span>Product release notes</span></li>
            <li><span>{product}</span></li><li><span>{page}</span></li></ul></nav>
          <header><h1>{page}</h1></header>
          <p>Upgrade from 6.1 or later.</p>
          {string.Concat(releases.Select(r => $"<h2 id=\"v{r.Version}\">{r.Version}<a class=\"hash-link\" href=\"#v{r.Version}\">&#8203;</a></h2><p>Release date: {r.Date}</p><ul><li>Fixed things in {r.Version}</li></ul>"))}
        </article></main></body></html>
        """;

    private static HttpClient Client(WebApplicationFactory<Program> app, string role, bool csrf = true)
    {
        var client = app.CreateClient();
        if (csrf) client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    [Fact]
    public void Reads_versions_only_where_a_release_date_follows()
    {
        const string text = "Snow Integration Manager 6\nUpgrade from 6.1 or later.\n6.4.2\u200B\nRelease date: 2026-12-03\nFixed SIM-1\n" +
                            "Version 6.4.1\nReleased: November 5, 2026\n6.4.0\nNo date here\nSee 6.3\n6.3.9\nRelease date: 3 October 2026\n";

        var releases = ReleaseVersions.Parse(text);

        Assert.Equal(
        [
            new ProductRelease("6.4.2", new DateOnly(2026, 12, 3)),
            new ProductRelease("6.4.1", new DateOnly(2026, 11, 5)),
            new ProductRelease("6.3.9", new DateOnly(2026, 10, 3)),
        ], releases);
    }

    [Theory]
    [InlineData("26.10.0", "26.9.9", 1)]
    [InlineData("6.4", "6.4.0", 0)]
    [InlineData("6.4.1", "6.4.10", -1)]
    public void Compares_versions_as_numbers(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(ReleaseVersions.Compare(a, b)));

    [Fact]
    public void Picks_each_products_newest_release_across_its_pages()
    {
        SharedVendorReleaseNote Note(string slug, string name, string url, string text) =>
            new() { Vendor = "Flexera", ProductSlug = slug, ProductName = name, Url = url, Title = name, ContentText = text };

        var latest = ReleaseVersions.Latest(
        [
            Note("snow-integration-manager", "Snow Integration Manager", "https://docs.flexera.com/a/", "5.9.0\nRelease date: 2025-01-01"),
            Note("snow-integration-manager", "Snow Integration Manager", "https://docs.flexera.com/b/", "6.10.0\nRelease date: 2026-12-01\n6.9.0\nRelease date: 2026-10-01"),
            Note("snow-license-manager", "Snow License Manager", "https://docs.flexera.com/c/", "10.2.1\nRelease date: 2026-11-20"),
            Note("snow-atlas", "Snow Atlas", "https://docs.flexera.com/d/", "No versions on this page"),
        ]);

        Assert.Equal(2, latest.Count);
        Assert.Equal(("Snow Integration Manager", "6.10.0", "https://docs.flexera.com/b/"), (latest[0].ProductName, latest[0].Version, latest[0].PageUrl));
        Assert.Equal(("Snow License Manager", "10.2.1"), (latest[1].ProductName, latest[1].Version));
    }

    [Fact]
    public void Keeps_each_agent_apart_and_adds_its_sub_pages_and_older_majors_to_its_history()
    {
        SharedVendorReleaseNote Page(string path, string title, string text) => new()
        {
            Vendor = "Flexera", ProductSlug = "snow-inventory", ProductName = "Snow Inventory", PageSlug = path.Split('/')[^1], Title = title,
            Url = $"https://docs.flexera.com/release-notes/on-premises/snow-inventory/{path}/", ContentText = text,
        };

        var latest = ReleaseVersions.Latest(
        [
            // The two Windows pages exactly as docs.flexera.com names them
            Page("snow-inventory-agent-for-windows-26", "Snow Inventory Agent for Windows 26", "26.2.0\nRelease date: 2026-11-01"),
            Page("snow-inventory-agent-for-windows-7", "Snow Inventory Agent for Windows 7", "7.6.0\nRelease date: 2025-12-01"),
            Page("snow-inventory-agent-for-macos-7", "Snow Inventory Agent for macOS 7", "7.4.2\nRelease date: 2026-10-01"),
            Page("snow-inventory-agent-for-linux-7", "Snow Inventory Agent for Linux 7", "7.5.1\nRelease date: 2026-09-01\n7.5.0\nRelease date: 2026-06-01"),
            Page("snow-inventory-agent-for-linux-7/previous-releases", "Previous releases", "7.4.0\nRelease date: 2026-01-01"),
            Page("snow-inventory-agent-for-windows-7/previous-releases", "Previous releases", "7.3.0\nRelease date: 2025-11-01"),
            Page("snow-inventory-agent-for-linux-6", "Snow Inventory Agent for Linux 6", "6.10.0\nRelease date: 2024-02-01\n6.9.0\nRelease date: 2023-10-01"),
        ]);

        Assert.Equal(
            ["Snow Inventory Agent for Linux", "Snow Inventory Agent for macOS", "Snow Inventory Agent for Windows"],
            latest.Select(l => l.ProductName));
        var linux = latest[0];
        Assert.Equal(("snow-inventory-agent-for-linux", "7.5.1"), (linux.ProductSlug, linux.Version));
        Assert.Equal(["7.5.1", "7.5.0", "7.4.0", "6.10.0", "6.9.0"], linux.Versions.Select(v => v.Version));
        Assert.Equal(["26.2.0", "7.6.0", "7.3.0"], latest[2].Versions.Select(v => v.Version));
        Assert.Equal(("26.2.0", "https://docs.flexera.com/release-notes/on-premises/snow-inventory/snow-inventory-agent-for-windows-26/"), (latest[2].Version, latest[2].PageUrl));
    }

    [Fact]
    public void A_sub_page_synced_before_its_product_page_is_named_from_the_product()
    {
        var only = ReleaseVersions.Latest(
        [
            new() { Vendor = "Flexera", ProductSlug = "snow-inventory", ProductName = "Snow Inventory", PageSlug = "previous-releases", Title = "Previous releases",
                Url = "https://docs.flexera.com/release-notes/on-premises/snow-inventory/snow-inventory-agent-for-macos-7/previous-releases/",
                ContentText = "7.1.0\nRelease date: 2025-05-01" },
        ]).Single();

        Assert.Equal(("snow-inventory-agent-for-macos", "Snow Inventory Agent for Macos", "7.1.0"), (only.ProductSlug, only.ProductName, only.Version));
    }

    [Theory]
    [InlineData("http://docs.flexera.com/release-notes/on-premises/a/b/")]
    [InlineData("https://docs.flexera.com.evil.example/release-notes/on-premises/a/b/")]
    [InlineData("https://evil.example/release-notes/on-premises/a/b/")]
    [InlineData("https://user:pw@docs.flexera.com/release-notes/on-premises/a/b/")]
    [InlineData("https://docs.flexera.com:8443/release-notes/on-premises/a/b/")]
    [InlineData("https://docs.flexera.com/other/a/b/")]
    [InlineData("https://docs.flexera.com/release-notes/on-premises/")]
    [InlineData("https://docs.flexera.com/release-notes/on-premises/a/../../../x/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public async Task Refuses_anything_but_a_docs_flexera_release_notes_page(string url)
    {
        var app = factory.WithWebHostBuilder(_ => { });
        await using var _ = app;

        var res = await Client(app, "Support").PostAsJsonAsync("/api/vendor-releases/capture",
            new { url, html = Page("P", "P 1", ("1.0.0", "2026-01-01")), save = true });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<InMemoryStore>().VendorReleaseNotes);
    }

    [Fact]
    public void Refuses_a_page_too_large_to_read()
    {
        var (_, _, error) = ReleaseCapture.Check(SimUrl, new string('x', ReleaseCapture.MaxHtmlChars + 1));
        Assert.NotNull(error);
    }

    [Fact]
    public async Task Preview_shows_the_versions_without_saving_then_save_stores_the_page_for_Home()
    {
        var app = factory.WithWebHostBuilder(_ => { });
        await using var _ = app;
        var client = Client(app, "Consultant");
        var html = Page("Snow Integration Manager", "Snow Integration Manager 6", ("6.4.2", "2026-12-03"), ("6.4.1", "2026-11-05"));

        var preview = (await (await client.PostAsJsonAsync("/api/vendor-releases/capture", new { url = SimUrl + "?x=1#6.4.2", html, save = false }))
            .Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(SimUrl, (string?)preview["url"]);
        Assert.Equal("Snow Integration Manager", (string?)preview["productName"]);
        Assert.Equal("6.4.2", (string?)preview["releases"]![0]!["version"]);
        Assert.Equal("2026-12-03", (string?)preview["releases"]![0]!["releaseDate"]);
        Assert.False((bool?)preview["saved"]);
        Assert.Empty(app.Services.GetRequiredService<InMemoryStore>().VendorReleaseNotes);

        var save = await client.PostAsJsonAsync("/api/vendor-releases/capture", new { url = SimUrl, html, save = true });
        save.EnsureSuccessStatusCode();
        // Saving the same page again updates it rather than adding a second row
        (await client.PostAsJsonAsync("/api/vendor-releases/capture", new { url = SimUrl, html, save = true })).EnsureSuccessStatusCode();
        Assert.Single(app.Services.GetRequiredService<InMemoryStore>().VendorReleaseNotes);

        var latest = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>("/api/vendor-releases/latest"))!;
        Assert.Equal("ok", (string?)latest["status"]);
        var product = latest["products"]!.AsArray().Single()!;
        Assert.Equal("Snow Integration Manager", (string?)product["productName"]);
        Assert.Equal("6.4.2", (string?)product["version"]);
        Assert.Equal("2026-12-03", (string?)product["releaseDate"]);
        Assert.Equal(SimUrl, (string?)product["pageUrl"]);

        // The Product Releases page: every version of the product with its own notes
        var detail = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/vendor-releases/products/{(string?)product["productSlug"]}"))!;
        Assert.Equal("Snow Integration Manager", (string?)detail["productName"]);
        var versions = detail["versions"]!.AsArray();
        Assert.Equal(["6.4.2", "6.4.1"], versions.Select(v => (string?)v!["version"]));
        Assert.Equal("Fixed things in 6.4.2", (string?)versions[0]!["notes"]);
        Assert.Equal("Fixed things in 6.4.1", (string?)versions[1]!["notes"]);
        Assert.Equal(SimUrl, (string?)versions[1]!["pageUrl"]);
        Assert.Equal(HttpStatusCode.NotFound, (await Client(app, "ReadOnly").GetAsync("/api/vendor-releases/products/nothing-synced")).StatusCode);
    }

    [Fact]
    public async Task A_page_with_no_dated_versions_is_not_saved()
    {
        var app = factory.WithWebHostBuilder(_ => { });
        await using var _ = app;

        var res = await Client(app, "Support").PostAsJsonAsync("/api/vendor-releases/capture",
            new { url = SimUrl, html = Page("Snow Integration Manager", "Snow Integration Manager 6"), save = true });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<InMemoryStore>().VendorReleaseNotes);
    }

    [Fact]
    public async Task Read_only_users_cannot_sync_and_a_request_without_the_CSRF_header_is_refused()
    {
        var app = factory.WithWebHostBuilder(_ => { });
        await using var _ = app;
        var body = new { url = SimUrl, html = Page("P", "P 1", ("1.0.0", "2026-01-01")), save = true };

        var readOnly = await Client(app, "ReadOnly").PostAsJsonAsync("/api/vendor-releases/capture", body);
        var noCsrf = await Client(app, "Admin", csrf: false).PostAsJsonAsync("/api/vendor-releases/capture", body);

        Assert.Equal(HttpStatusCode.Forbidden, readOnly.StatusCode);
        Assert.False(noCsrf.IsSuccessStatusCode);
        Assert.Empty(app.Services.GetRequiredService<InMemoryStore>().VendorReleaseNotes);
    }
}
