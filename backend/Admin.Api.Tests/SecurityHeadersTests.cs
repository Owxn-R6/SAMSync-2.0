using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>
/// The Content Security Policy is enforced on the admin console and on Sync (nginx), and the two stay the same.
/// An enforced policy blocks inline script, so neither index.html may carry one.
/// </summary>
public sealed class SecurityHeadersTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task The_console_and_sync_enforce_the_same_policy()
    {
        var res = await factory.CreateClient().GetAsync("/api/health");
        var consolePolicy = res.Headers.GetValues("Content-Security-Policy").Single();

        var nginx = File.ReadAllText(Path.Combine(RepositoryRoot(), "frontend", "security-headers.conf"));
        Assert.DoesNotContain("Report-Only", nginx);
        var syncPolicy = Regex.Match(nginx, "add_header Content-Security-Policy \"([^\"]+)\" always;").Groups[1].Value;

        Assert.Equal(consolePolicy, syncPolicy);
        Assert.Contains("script-src 'self';", consolePolicy);
        Assert.Contains("frame-ancestors 'none'", consolePolicy);
        Assert.DoesNotContain("unsafe-eval", consolePolicy);
    }

    [Theory]
    [InlineData("frontend")]
    [InlineData("admin-frontend")]
    public void Index_html_has_no_inline_script_or_handler(string app)
    {
        var html = File.ReadAllText(Path.Combine(RepositoryRoot(), app, "index.html"));

        Assert.DoesNotMatch(new Regex(@"<script(?![^>]*\bsrc=)[^>]*>", RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new Regex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase), html);
        Assert.Contains("<script src=\"/theme-init.js\"></script>", html);
        Assert.True(File.Exists(Path.Combine(RepositoryRoot(), app, "public", "theme-init.js")));
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
