using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSyncOrbit.Documents;

namespace SamSync.Api.Controllers;

/// <summary>The Help page's videos, with their captions and opening picture. Signed-in people only.</summary>
[ApiController]
[Route("api/help/media")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class HelpMediaController(IHelpMediaStore store) : ControllerBase
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["sync-quick-start.mp4"] = "video/mp4",
        ["sync-quick-start.vtt"] = "text/vtt",
        ["sync-quick-start.jpg"] = "image/jpeg",
    };

    [HttpGet("{name}")]
    public async Task<IActionResult> Get(string name, CancellationToken ct)
    {
        if (!Files.TryGetValue(name, out var type)) return NotFound();
        // Not uploaded here, such as on a developer's machine: nothing to show rather than a fault, and the page hides its player
        if (await store.OpenAsync(name, ct) is not { } file) return NoContent();
        Response.Headers.CacheControl = "private, max-age=3600";
        return File(file, type, enableRangeProcessing: true);
    }
}
