using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/custom-reports")]
[Authorize]
public sealed class CustomReportsController(ISamSyncRepository repo) : ControllerBase
{
    private const int MaxNameLength = 120;
    private const int MaxDescriptionLength = 500;
    private const int MaxPagesJsonBytes = 512 * 1024;

    private Guid? CurrentUserId()
    {
        if (User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient))
            return null;
        return Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }

    private string CurrentEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "unknown@local";

    private string CurrentName()
        => User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.Email) ?? "User";

    private bool IsElevated()
        => User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Lead);

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.CustomReportsRead)]
    public async Task<ActionResult<IReadOnlyList<CustomReportDto>>> GetAll(CancellationToken ct)
        => Ok(await repo.GetCustomReportsAsync(CurrentUserId(), CurrentEmail(), IsElevated(), ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.CustomReportsWrite)]
    public async Task<ActionResult<CustomReportDto>> Create([FromBody] SaveCustomReportRequest req, CancellationToken ct)
    {
        var error = Validate(req);
        if (error is not null) return BadRequest(new { error });

        var created = await repo.CreateCustomReportAsync(req, CurrentUserId(), CurrentEmail(), CurrentName(), ct);
        return Created($"/api/custom-reports/{created.Id}", created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.CustomReportsWrite)]
    public async Task<ActionResult<CustomReportDto>> Update(string id, [FromBody] SaveCustomReportRequest req, CancellationToken ct)
    {
        var error = Validate(req);
        if (error is not null) return BadRequest(new { error });

        var result = await repo.UpdateCustomReportAsync(id, req, CurrentUserId(), CurrentEmail(), CurrentName(), IsElevated(), ct);
        return result.Status switch
        {
            CustomReportMutationStatus.NotFound => NotFound(),
            CustomReportMutationStatus.Forbidden => Forbid(),
            _ => Ok(result.Report)
        };
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.CustomReportsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var status = await repo.DeleteCustomReportAsync(id, CurrentUserId(), CurrentEmail(), IsElevated(), ct);
        return status switch
        {
            CustomReportMutationStatus.NotFound => NotFound(),
            CustomReportMutationStatus.Forbidden => Forbid(),
            _ => NoContent()
        };
    }

    private static string? Validate(SaveCustomReportRequest req)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > MaxNameLength)
            return $"Report name must be between 1 and {MaxNameLength} characters.";

        if ((req.Description?.Length ?? 0) > MaxDescriptionLength)
            return $"Description must be at most {MaxDescriptionLength} characters.";

        if (!string.IsNullOrWhiteSpace(req.Visibility)
            && !string.Equals(req.Visibility.Trim(), "Shared", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(req.Visibility.Trim(), "Personal", StringComparison.OrdinalIgnoreCase))
        {
            return "Visibility must be 'Shared' or 'Personal'.";
        }

        var pagesJson = string.IsNullOrWhiteSpace(req.PagesJson) ? "[]" : req.PagesJson.Trim();
        if (Encoding.UTF8.GetByteCount(pagesJson) > MaxPagesJsonBytes)
            return "Report definition exceeds the 512 KB limit.";

        try
        {
            using var doc = JsonDocument.Parse(pagesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return "pagesJson must be a JSON array.";
        }
        catch (JsonException)
        {
            return "pagesJson must be valid JSON.";
        }

        return null;
    }
}
