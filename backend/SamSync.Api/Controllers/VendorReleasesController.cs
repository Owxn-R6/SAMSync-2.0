using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData.ReleaseNotes;

namespace SamSync.Api.Controllers;

/// <summary>
/// Vendor product versions for SAMSync's Home page. docs.flexera.com blocks automated readers, so a person opens a
/// release notes page in their own browser and presses the Sync button, which sends the page here.
/// </summary>
[ApiController]
[Route("api/vendor-releases")]
public sealed class VendorReleasesController(IVendorReleaseStore store, ILogger<VendorReleasesController> logger) : ControllerBase
{
    public sealed record CaptureRequest(string? Url, string? Html, bool Save);

    /// <summary>Each product's newest version and release date, from every page synced so far.</summary>
    [HttpGet("latest")]
    [Authorize(Policy = AuthorizationPolicies.ReleasesRead)]
    public async Task<IActionResult> Latest(CancellationToken ct)
    {
        var notes = await store.ListAsync(ct);
        if (notes is null)
        {
            return Ok(new { status = "unavailable", products = Array.Empty<object>(), pages = 0, pagesWithoutVersions = Array.Empty<object>() });
        }

        var products = ReleaseVersions.Latest(notes).Select(l => new
        {
            vendor = l.Vendor,
            productSlug = l.ProductSlug,
            productName = l.ProductName,
            version = l.Version,
            releaseDate = l.ReleaseDate.ToString("yyyy-MM-dd"),
            pageUrl = l.PageUrl,
            pageTitle = l.PageTitle,
            checkedAt = l.CheckedAt,
            versions = l.Versions.Select(v => new { version = v.Version, releaseDate = v.ReleaseDate.ToString("yyyy-MM-dd") }),
        });
        var without = notes
            .Where(n => ReleaseVersions.Parse(n.ContentText).Count == 0)
            .OrderBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .Select(n => new { title = n.Title, url = n.Url })
            .Take(50);

        return Ok(new { status = "ok", products, pages = notes.Count, pagesWithoutVersions = without });
    }

    /// <summary>One product's every version, newest first, each with its release notes and the page it came from.</summary>
    [HttpGet("products/{slug}")]
    [Authorize(Policy = AuthorizationPolicies.ReleasesRead)]
    public async Task<IActionResult> Product(string slug, CancellationToken ct)
    {
        var notes = await store.ListAsync(ct);
        var product = notes is null ? null : ReleaseVersions.Latest(notes)
            .FirstOrDefault(l => string.Equals(l.ProductSlug, slug, StringComparison.OrdinalIgnoreCase));
        if (product is null)
        {
            return NotFound(new { error = "No synced release notes for this product." });
        }

        return Ok(new
        {
            vendor = product.Vendor,
            productSlug = product.ProductSlug,
            productName = product.ProductName,
            versions = ReleaseVersions.History(notes!, product.ProductSlug).Select(v => new
            {
                version = v.Version,
                releaseDate = v.ReleaseDate.ToString("yyyy-MM-dd"),
                notes = v.Notes,
                pageUrl = v.PageUrl,
                pageTitle = v.PageTitle,
                checkedAt = v.CheckedAt,
            }),
        });
    }

    /// <summary>
    /// Reads a page sent by the Sync button. With save false it only shows what it found; with save true it also
    /// stores the page. Only docs.flexera.com release notes pages with at least one version are saved.
    /// </summary>
    [HttpPost("capture")]
    [Authorize(Policy = AuthorizationPolicies.ReleasesWrite)]
    [RequestSizeLimit(8_000_000)]
    public async Task<IActionResult> Capture([FromBody] CaptureRequest request, CancellationToken ct)
    {
        var (url, prefix, error) = ReleaseCapture.Check(request.Url, request.Html);
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        var page = FlexeraReleaseNotePage.Parse(url!, prefix!, request.Html!);
        var releases = ReleaseVersions.Parse(page.ContentText);
        if (request.Save && releases.Count == 0)
        {
            return BadRequest(new { error = "No versions with a release date were found on this page, so it wasn't saved." });
        }

        if (request.Save)
        {
            await store.SaveAsync(page, DateTimeOffset.UtcNow, ct);
            logger.LogInformation("Saved release notes page {Url} ({Count} releases) from the Sync button.", page.Url.ReplaceLineEndings(" "), releases.Count);
        }

        return Ok(new
        {
            url = page.Url,
            title = page.Title,
            productName = page.ProductName,
            productSlug = page.ProductSlug,
            releases = releases.Select(r => new { version = r.Version, releaseDate = r.ReleaseDate.ToString("yyyy-MM-dd") }),
            saved = request.Save,
        });
    }
}
