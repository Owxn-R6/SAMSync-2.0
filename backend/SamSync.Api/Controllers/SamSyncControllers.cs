using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var (mode, dbOk) = await repo.GetHealthAsync(ct);
        return Ok(new { status = "healthy", service = "SamSync.Api", version = "2.0.0", dataMode = mode, dbConnected = dbOk });
    }
}

[ApiController]
[Route("api/accounts")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class AccountsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Account>>> GetAll(CancellationToken ct) => Ok(await repo.GetAccountsAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<Account>> Create([FromBody] Account account, CancellationToken ct)
    {
        var created = await repo.CreateAccountAsync(account, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<Account>> Update(string id, [FromBody] Account updated, CancellationToken ct)
    {
        var res = await repo.UpdateAccountAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }
}

[ApiController]
[Route("api/renewals")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class RenewalsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<AccountRenewal>>> GetAll([FromQuery] string? accountId, CancellationToken ct)
        => Ok(await repo.GetRenewalsAsync(accountId, ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountRenewal>> Create([FromBody] AccountRenewal renewal, CancellationToken ct)
        => Ok(await repo.CreateRenewalAsync(renewal, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountRenewal>> Update(string id, [FromBody] AccountRenewal updated, CancellationToken ct)
    {
        var res = await repo.UpdateRenewalAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }
}

[ApiController]
[Route("api/consultancy")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class ConsultancyController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ConsultancyProject>>> GetAll(CancellationToken ct) => Ok(await repo.GetProjectsAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<ActionResult<ConsultancyProject>> Create([FromBody] ConsultancyProject project, CancellationToken ct)
    {
        var created = await repo.CreateProjectAsync(project, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<ActionResult<ConsultancyProject>> Update(string id, [FromBody] ConsultancyProject updated, CancellationToken ct)
    {
        var res = await repo.UpdateProjectAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }
}

[ApiController]
[Route("api/tasks")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class TasksController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ConsultancyTask>>> GetAll(CancellationToken ct) => Ok(await repo.GetTasksAsync(ct));
}

[ApiController]
[Route("api/documents")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class DocumentsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<SamDocument>>> GetAll(CancellationToken ct) => Ok(await repo.GetDocumentsAsync(ct));
}

[ApiController]
[Route("api/servers")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class ServersController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<MasterServer>>> GetAll(CancellationToken ct) => Ok(await repo.GetServersAsync(ct));
}

[ApiController]
[Route("api/cases")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class CasesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<SupportCase>>> GetAll(CancellationToken ct) => Ok(await repo.GetCasesAsync(ct));
}

[ApiController]
[Route("api/mappings")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class MappingsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ServiceNowAccountMapping>>> GetAll(CancellationToken ct) => Ok(await repo.GetMappingsAsync(ct));
}

[ApiController]
[Route("api/bugs")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class BugsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<BugReport>>> GetAll(CancellationToken ct) => Ok(await repo.GetBugsAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public async Task<ActionResult<BugReport>> Create([FromBody] BugReport bug, CancellationToken ct)
        => Ok(await repo.CreateBugAsync(bug, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));
}

[ApiController]
[Route("api/features")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class FeaturesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<FeatureRequest>>> GetAll(CancellationToken ct) => Ok(await repo.GetFeaturesAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public async Task<ActionResult<FeatureRequest>> Create([FromBody] FeatureRequest feature, CancellationToken ct)
        => Ok(await repo.CreateFeatureAsync(feature, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));
}

[ApiController]
[Route("api/users")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class UsersController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<AppUser>>> GetAll(CancellationToken ct) => Ok(await repo.GetUsersAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> Create([FromBody] CreateUserPayload payload, CancellationToken ct)
    {
        Guid? actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)
            ? parsed
            : null;
        try
        {
            var result = await repo.CreateUserAsync(payload, actorId, ct);
            return Created($"/api/users/{result.User.Id}", new
            {
                user = result.User,
                temporaryPassword = result.TemporaryPassword,
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateUserPayload payload, CancellationToken ct)
    {
        Guid? actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)
            ? parsed
            : null;
        try
        {
            var updated = await repo.UpdateUserAsync(id, payload, actorId, ct);
            return updated is null ? NotFound(new { error = "User not found." }) : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        Guid? actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)
            ? parsed
            : null;
        try
        {
            var removed = await repo.DeleteUserAsync(id, actorId, ct);
            return removed ? Ok(new { removed = true, id }) : NotFound(new { error = "User not found." });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}

[ApiController]
[Route("api/pages")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class PagesController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public IActionResult GetAll() => Ok(new { overrides = store.PageOverrides, customPages = store.CustomPages });

    [HttpPut("overrides")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public ActionResult<PageOverride> SaveOverride([FromBody] PageOverride pageOverride)
    {
        store.PageOverrides[pageOverride.RoutePath] = pageOverride;
        return Ok(pageOverride);
    }

    [HttpPost("custom")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public ActionResult<CustomPage> SaveCustomPage([FromBody] CustomPage customPage)
    {
        store.CustomPages.RemoveAll(p => p.Slug == customPage.Slug);
        store.CustomPages.Add(customPage);
        return Ok(customPage);
    }
}

[ApiController]
[Route("api/notes")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class NotesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<TimelineNote>>> GetAll([FromQuery] string? entityType, [FromQuery] string? entityId, CancellationToken ct)
        => Ok(await repo.GetNotesAsync(entityType, entityId, ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<ActionResult<TimelineNote>> Create([FromBody] TimelineNote note, CancellationToken ct)
        => Ok(await repo.CreateNoteAsync(note, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteNoteAsync(id, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/notifications")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class NotificationsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<NotificationDto>>> GetAll(CancellationToken ct)
        => Ok(await repo.GetNotificationsAsync(ct));

    [HttpPost("{id}/read")]
    public async Task<IActionResult> MarkRead(string id, CancellationToken ct)
        => await repo.MarkNotificationReadAsync(id, ct) ? NoContent() : NotFound();
}
