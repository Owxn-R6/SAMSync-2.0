using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>#469: the console's index.html must be revalidated every time, or a deploy leaves browsers on the old console.</summary>
public sealed class SpaCacheHeaderTests : IDisposable
{
    private readonly string _webRoot = Directory.CreateTempSubdirectory("admin-webroot-").FullName;
    private readonly WebApplicationFactory<Program> _factory;

    public SpaCacheHeaderTests()
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><title>console</title>");
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc123.js"), "console.log(1)");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseWebRoot(_webRoot));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/settings")]
    public async Task Index_html_and_the_spa_fallback_are_never_cached_silently(string path)
    {
        var response = await _factory.CreateClient().GetAsync(path);

        response.EnsureSuccessStatusCode();
        Assert.Contains("console", await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.True(response.Headers.CacheControl?.MustRevalidate);
    }

    [Fact]
    public async Task Hashed_assets_keep_their_default_caching()
    {
        var response = await _factory.CreateClient().GetAsync("/assets/index-abc123.js");

        response.EnsureSuccessStatusCode();
        Assert.Null(response.Headers.CacheControl);
    }

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }
}
