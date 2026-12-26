using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #595: active shared email templates for drafting customer communications locally. Sync never sends email.
/// </summary>
[ApiController]
[Route("api/email-templates")]
[Authorize(Policy = AuthorizationPolicies.AccountsRead)]
public sealed class EmailTemplatesController(IServiceProvider services) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetActive(CancellationToken ct)
    {
        if (services.GetReferencePlatformDb() is { } db)
        {
            var rows = await db.EmailTemplates.AsNoTracking()
                .Where(t => t.IsActive)
                .OrderBy(t => t.Category).ThenBy(t => t.Name)
                .Select(t => new { id = t.Id, name = t.Name, category = t.Category, subject = t.Subject, body = t.Body })
                .ToListAsync(ct);
            return Ok(rows);
        }

        return Ok(SamEmailTemplate.SeedDefaults()
            .Where(t => t.IsActive)
            .OrderBy(t => t.Category).ThenBy(t => t.Name)
            .Select(t => new { id = t.Id, name = t.Name, category = t.Category, subject = t.Subject, body = t.Body }));
    }
}
