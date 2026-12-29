using SamSyncOrbit.SharedData;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSync.Api.Services;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/calendar")]
[Authorize]
public sealed class CalendarController(ICalendarService calendar) : ControllerBase
{
    [HttpGet("events")]
    [Authorize(Policy = AuthorizationPolicies.CalendarRead)]
    public async Task<ActionResult<IReadOnlyList<CalendarEventDto>>> GetEvents(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? accountId,
        [FromQuery] string? eventType,
        CancellationToken ct)
    {
        var today = LondonClock.Today();
        var fromDate = DateOnly.TryParse(from, out var parsedFrom) ? parsedFrom : today.AddDays(-7);
        var toDate = DateOnly.TryParse(to, out var parsedTo) ? parsedTo : fromDate.AddMonths(3);
        if (toDate < fromDate)
        {
            return BadRequest(new { error = "'to' date must be on or after 'from' date." });
        }

        return Ok(await calendar.GetEventsAsync(fromDate, toDate, accountId, eventType, ct));
    }

    [HttpPost("events")]
    [Authorize(Policy = AuthorizationPolicies.CalendarWrite)]
    public async Task<ActionResult<CalendarEventDto>> CreateEvent(
        [FromBody] CreateCalendarEventRequest request,
        CancellationToken ct)
    {
        try
        {
            var created = await calendar.CreateEventAsync(request, ActorEmail, ct);
            return Ok(created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPatch("events/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CalendarWrite)]
    public async Task<ActionResult<RescheduleResultDto>> UpdateEvent(
        Guid id,
        [FromBody] UpdateCalendarEventRequest request,
        CancellationToken ct)
    {
        try
        {
            var updated = await calendar.UpdateEventAsync(id, request, ActorEmail, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpDelete("events/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CalendarDelete)]
    public async Task<IActionResult> DeleteEvent(Guid id, CancellationToken ct)
        => await calendar.DeleteEventAsync(id, ActorEmail, ct) ? NoContent() : NotFound();

    [HttpGet("rules")]
    [Authorize(Policy = AuthorizationPolicies.CalendarManage)]
    public async Task<ActionResult<IReadOnlyList<CalendarRuleWithAccountsDto>>> GetRules(CancellationToken ct)
        => Ok(await calendar.GetRulesAsync(ct));

    [HttpPost("rules")]
    [Authorize(Policy = AuthorizationPolicies.CalendarManage)]
    public async Task<ActionResult<CalendarRuleWithAccountsDto>> CreateRule(
        [FromBody] UpsertCalendarRuleRequest request,
        CancellationToken ct)
    {
        try
        {
            var created = await calendar.CreateRuleAsync(request, ActorEmail, ct);
            return Ok(created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPut("rules/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CalendarManage)]
    public async Task<ActionResult<CalendarRuleWithAccountsDto>> UpdateRule(
        Guid id,
        [FromBody] UpsertCalendarRuleRequest request,
        CancellationToken ct)
    {
        try
        {
            var updated = await calendar.UpdateRuleAsync(id, request, ActorEmail, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpDelete("rules/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CalendarManage)]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken ct)
        => await calendar.DeleteRuleAsync(id, ActorEmail, ct) ? NoContent() : NotFound();

    [HttpPut("rules/{id:guid}/accounts/{accountId}")]
    [Authorize(Policy = AuthorizationPolicies.CalendarManage)]
    public async Task<ActionResult<CalendarRuleAccountSettingDto>> UpdateRuleAccountSetting(
        Guid id,
        string accountId,
        [FromBody] UpdateRuleAccountSettingRequest request,
        CancellationToken ct)
    {
        try
        {
            var updated = await calendar.UpdateRuleAccountSettingAsync(id, accountId, request, ActorEmail, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("rules/{id:guid}/generate")]
    [Authorize(Policy = AuthorizationPolicies.CalendarManage)]
    public async Task<ActionResult<CalendarSyncResultDto>> GenerateRuleEvents(Guid id, CancellationToken ct)
    {
        var result = await calendar.SyncRuleEventsAsync(id, ActorEmail, ct);
        return result is null ? NotFound() : Ok(result);
    }

    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
}
