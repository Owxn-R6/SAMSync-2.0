using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Api.Auth;
using SamSyncOrbit.SharedData;

namespace Orbit.Api.Controllers;

/// <summary>
/// Read-only access to ORBIT Page Studio overrides and custom pages managed by the Unified Admin Console.
/// </summary>
[ApiController]
[Route("api/pages")]
[Authorize(Policy = OrbitPolicies.AnyAuthenticated)]
public sealed class PagesController(IServiceProvider services) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new
            {
                overrides = new Dictionary<string, object>(),
                customPages = Array.Empty<object>(),
            });
        }

        var overrides = await db.SharedPageOverrides.AsNoTracking()
            .Where(o => o.AppKey == "orbit")
            .ToDictionaryAsync(
                o => o.RoutePath,
                o => new
                {
                    routePath = o.RoutePath,
                    title = o.Title,
                    description = o.Description,
                    customHtml = o.CustomHtml,
                    updatedBy = o.UpdatedBy,
                    updatedAt = o.UpdatedAt.ToString("O"),
                },
                ct);

        var customPages = await db.SharedCustomPages.AsNoTracking()
            .Where(c => c.AppKey == "orbit")
            .OrderBy(c => c.Title)
            .Select(c => new
            {
                slug = c.Slug,
                title = c.Title,
                description = c.Description,
                htmlContent = c.HtmlContent,
                updatedBy = c.UpdatedBy,
                updatedAt = c.UpdatedAt.ToString("O"),
            })
            .ToListAsync(ct);

        return Ok(new { overrides, customPages });
    }
}
