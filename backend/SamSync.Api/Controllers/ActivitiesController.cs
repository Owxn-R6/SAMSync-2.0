using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #173: the customer activity log. Anyone with accounts:write can log one; only its author, an Admin or a Lead
/// can change or delete it.
/// </summary>
[ApiController]
[Route("api/activities")]
[Authorize]
public sealed class ActivitiesController(ISamSyncRepository repo) : ControllerBase
{
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<AccountActivity>>> GetAll(
        [FromQuery] string? accountId, [FromQuery] string? followUpDueBy, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(followUpDueBy) && AccountItemValidation.ParseDate(followUpDueBy) is null)
            return BadRequest(new { error = "followUpDueBy must be a date (yyyy-MM-dd)." });
        var activities = await repo.GetActivitiesAsync(accountId, followUpDueBy, ct);
        foreach (var a in activities) a.CanEdit = CanEdit(a);
        return Ok(activities);
    }

    [HttpGet("last-touch")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IReadOnlyDictionary<string, string>>> GetLastTouch(CancellationToken ct)
        => Ok(await repo.GetLastTouchAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountActivity>> Create([FromBody] AccountActivity activity, CancellationToken ct)
    {
        if (AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow, await TypesAsync(ct)) is { } error) return BadRequest(new { error });
        if (AccountFieldOptions.AssigneeErrors(nameof(AccountActivity.FollowUpOwnerUserId), activity.FollowUpOwnerUserId, null, await repo.GetUsersAsync(ct), TeamWork.FollowUps) is { Count: > 0 } errors)
            return ValidationProblem(new ValidationProblemDetails(errors));
        // Issue #663: a linked case or project must be that customer's own
        if (!string.IsNullOrEmpty(activity.CaseId) && (await repo.GetCaseAsync(activity.CaseId, ct))?.AccountId != activity.AccountId)
            return BadRequest(new { error = "That case isn't this customer's." });
        if (!string.IsNullOrEmpty(activity.ConsultancyProjectId)
            && !(await repo.GetProjectsAsync(ct)).Any(p => p.Id == activity.ConsultancyProjectId && p.AccountId == activity.AccountId))
            return BadRequest(new { error = "That project isn't this customer's." });
        var created = await repo.CreateActivityAsync(activity, ActorEmail, ct);
        if (created is null) return BadRequest(new { error = "Customer not found." });
        created.CanEdit = CanEdit(created);
        return Ok(created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountActivity>> Update(string id, [FromBody] AccountActivity activity, CancellationToken ct)
    {
        var existing = await repo.GetActivityAsync(id, ct);
        if (existing is null) return NotFound();
        if (!CanEdit(existing)) return Forbid();
        activity.AccountId = existing.AccountId;
        if (AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow, await TypesAsync(ct), existing.Type) is { } error) return BadRequest(new { error });
        if (AccountFieldOptions.AssigneeErrors(nameof(AccountActivity.FollowUpOwnerUserId), activity.FollowUpOwnerUserId, existing.FollowUpOwnerUserId, await repo.GetUsersAsync(ct), TeamWork.FollowUps) is { Count: > 0 } errors)
            return ValidationProblem(new ValidationProblemDetails(errors));
        var updated = await repo.UpdateActivityAsync(id, activity, ActorEmail, ct);
        if (updated is null) return NotFound();
        updated.CanEdit = true;
        return Ok(updated);
    }

    private async Task<IReadOnlyList<string>> TypesAsync(CancellationToken ct) => (await repo.GetOptionListsAsync(ct))[OptionLists.ActivityType];

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ActivitiesDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var existing = await repo.GetActivityAsync(id, ct);
        if (existing is null) return NotFound();
        if (!CanEdit(existing)) return Forbid();
        return await repo.DeleteActivityAsync(id, ActorEmail, ct) ? NoContent() : NotFound();
    }

    private bool CanEdit(AccountActivity activity)
        => User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Lead) || User.IsInRole(Roles.Cjt)
            || (User.IsInRole(Roles.Consultant) || User.IsInRole(Roles.Support) || User.HasClaim(ApiClientAuthService.ScopeClaim, "accounts:write"))
                && ActorEmail.Length > 0 && ActorEmail.Equals(activity.AuthorEmail, StringComparison.OrdinalIgnoreCase);
}
