using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;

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
        if (AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow) is { } error) return BadRequest(new { error });
        if (await SettleOwnerAsync(activity, null, ct) is { } ownerError) return BadRequest(new { error = ownerError });
        var created = await repo.CreateActivityAsync(activity, ActorEmail, ct);
        if (created is null) return BadRequest(new { error = "Account not found." });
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
        if (AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow) is { } error) return BadRequest(new { error });
        if (await SettleOwnerAsync(activity, existing, ct) is { } ownerError) return BadRequest(new { error = ownerError });
        var updated = await repo.UpdateActivityAsync(id, activity, ActorEmail, ct);
        if (updated is null) return NotFound();
        updated.CanEdit = true;
        return Ok(updated);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ActivitiesDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var existing = await repo.GetActivityAsync(id, ct);
        if (existing is null) return NotFound();
        if (!CanEdit(existing)) return Forbid();
        return await repo.DeleteActivityAsync(id, ActorEmail, ct) ? NoContent() : NotFound();
    }

    /// <summary>Issue #486: the follow-up owner is a user who can be assigned to (an older typed name is kept while unchanged).</summary>
    private async Task<string?> SettleOwnerAsync(AccountActivity activity, AccountActivity? existing, CancellationToken ct)
        => Assignees.Settle(await repo.GetUsersAsync(ct), "Follow-up owner", activity.FollowUpOwnerUserId, activity.FollowUpOwner,
            existing?.FollowUpOwnerUserId, existing?.FollowUpOwner, (uid, name) => (activity.FollowUpOwnerUserId, activity.FollowUpOwner) = (uid, name));

    private bool CanEdit(AccountActivity activity)
        => User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Lead) || User.IsInRole(Roles.Cjt)
            || (User.IsInRole(Roles.Consultant) || User.IsInRole(Roles.Support) || User.HasClaim(ApiClientAuthService.ScopeClaim, "accounts:write"))
                && ActorEmail.Length > 0 && ActorEmail.Equals(activity.AuthorEmail, StringComparison.OrdinalIgnoreCase);
}
