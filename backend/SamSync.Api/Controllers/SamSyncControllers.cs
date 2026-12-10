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
[Authorize]
public sealed class AccountsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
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

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteAccountAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/renewals")]
[Authorize]
public sealed class RenewalsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.RenewalsRead)]
    public async Task<ActionResult<IEnumerable<AccountRenewal>>> GetAll([FromQuery] string? accountId, CancellationToken ct)
        => Ok(await repo.GetRenewalsAsync(accountId, ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.RenewalsWrite)]
    public async Task<ActionResult<AccountRenewal>> Create([FromBody] AccountRenewal renewal, CancellationToken ct)
        => Ok(await repo.CreateRenewalAsync(renewal, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsWrite)]
    public async Task<ActionResult<AccountRenewal>> Update(string id, [FromBody] AccountRenewal updated, CancellationToken ct)
    {
        var res = await repo.UpdateRenewalAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteRenewalAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/consultancy")]
[Authorize]
public sealed class ConsultancyController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyRead)]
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

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteProjectAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/tasks")]
[Authorize]
public sealed class TasksController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.TasksRead)]
    public async Task<ActionResult<IEnumerable<ConsultancyTask>>> GetAll(CancellationToken ct) => Ok(await repo.GetTasksAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<ActionResult<ConsultancyTask>> Create([FromBody] ConsultancyTask task, CancellationToken ct)
    {
        var created = await repo.CreateTaskAsync(task, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<ActionResult<ConsultancyTask>> Update(string id, [FromBody] ConsultancyTask updated, CancellationToken ct)
    {
        var res = await repo.UpdateTaskAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.TasksDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteTaskAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/documents")]
[Authorize]
public sealed class DocumentsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<ActionResult<IEnumerable<SamDocument>>> GetAll(CancellationToken ct) => Ok(await repo.GetDocumentsAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<ActionResult<SamDocument>> Create([FromBody] SamDocument document, CancellationToken ct)
    {
        var created = await repo.CreateDocumentAsync(document, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<ActionResult<SamDocument>> Update(string id, [FromBody] SamDocument updated, CancellationToken ct)
    {
        var res = await repo.UpdateDocumentAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteDocumentAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/servers")]
[Authorize]
public sealed class ServersController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ServersRead)]
    public async Task<ActionResult<IEnumerable<MasterServer>>> GetAll(CancellationToken ct) => Ok(await repo.GetServersAsync(ct));
}

[ApiController]
[Route("api/cases")]
[Authorize]
public sealed class CasesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<ActionResult<IEnumerable<SupportCase>>> GetAll(CancellationToken ct) => Ok(await repo.GetCasesAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<ActionResult<SupportCase>> Create([FromBody] SupportCase supportCase, CancellationToken ct)
    {
        var created = await repo.CreateCaseAsync(supportCase, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<ActionResult<SupportCase>> Update(string id, [FromBody] SupportCase updated, CancellationToken ct)
    {
        var res = await repo.UpdateCaseAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.CasesDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteCaseAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/mappings")]
[Authorize]
public sealed class MappingsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.MappingsRead)]
    public async Task<ActionResult<IEnumerable<ServiceNowAccountMapping>>> GetAll(CancellationToken ct) => Ok(await repo.GetMappingsAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.MappingsWrite)]
    public async Task<ActionResult<ServiceNowAccountMapping>> Create([FromBody] ServiceNowAccountMapping mapping, CancellationToken ct)
    {
        var created = await repo.CreateMappingAsync(mapping, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.MappingsWrite)]
    public async Task<ActionResult<ServiceNowAccountMapping>> Update(string id, [FromBody] ServiceNowAccountMapping updated, CancellationToken ct)
    {
        var res = await repo.UpdateMappingAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.MappingsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteMappingAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/bugs")]
[Authorize]
public sealed class BugsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.BugsRead)]
    public async Task<ActionResult<IEnumerable<BugReport>>> GetAll(CancellationToken ct) => Ok(await repo.GetBugsAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public async Task<ActionResult<BugReport>> Create([FromBody] BugReport bug, CancellationToken ct)
        => Ok(await repo.CreateBugAsync(bug, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public async Task<ActionResult<BugReport>> Update(string id, [FromBody] BugReport updated, CancellationToken ct)
    {
        var res = await repo.UpdateBugAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.BugsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteBugAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/features")]
[Authorize]
public sealed class FeaturesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.BugsRead)]
    public async Task<ActionResult<IEnumerable<FeatureRequest>>> GetAll(CancellationToken ct) => Ok(await repo.GetFeaturesAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public async Task<ActionResult<FeatureRequest>> Create([FromBody] FeatureRequest feature, CancellationToken ct)
        => Ok(await repo.CreateFeatureAsync(feature, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public async Task<ActionResult<FeatureRequest>> Update(string id, [FromBody] FeatureRequest updated, CancellationToken ct)
    {
        var res = await repo.UpdateFeatureAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.BugsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteFeatureAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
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
[Authorize]
public sealed class PagesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.PagesRead)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var state = await repo.GetPageStudioAsync(ct);
        return Ok(new { overrides = state.Overrides, customPages = state.CustomPages });
    }

    [HttpPut("overrides")]
    [Authorize(Policy = AuthorizationPolicies.PagesWrite)]
    public async Task<ActionResult<PageOverride>> SaveOverride([FromBody] PageOverride pageOverride, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pageOverride.RoutePath))
        {
            return BadRequest(new { error = "routePath is required." });
        }

        var saved = await repo.SavePageOverrideAsync(
            pageOverride,
            User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            ct);
        return Ok(saved);
    }

    [HttpDelete("overrides")]
    [Authorize(Policy = AuthorizationPolicies.PagesWrite)]
    public async Task<IActionResult> DeleteOverride([FromQuery] string routePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(routePath))
        {
            return BadRequest(new { error = "routePath query parameter is required." });
        }

        var removed = await repo.DeletePageOverrideAsync(
            routePath,
            User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            ct);
        return removed ? NoContent() : NotFound();
    }

    [HttpPost("custom")]
    [Authorize(Policy = AuthorizationPolicies.PagesWrite)]
    public async Task<ActionResult<CustomPage>> SaveCustomPage([FromBody] CustomPage customPage, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(customPage.Slug) || string.IsNullOrWhiteSpace(customPage.Title))
        {
            return BadRequest(new { error = "slug and title are required." });
        }

        var saved = await repo.SaveCustomPageAsync(
            customPage,
            User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            ct);
        return Ok(saved);
    }

    [HttpDelete("custom/{slug}")]
    [Authorize(Policy = AuthorizationPolicies.PagesWrite)]
    public async Task<IActionResult> DeleteCustomPage(string slug, CancellationToken ct)
        => await repo.DeleteCustomPageAsync(slug, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct)
            ? NoContent()
            : NotFound();
}

[ApiController]
[Route("api/notes")]
[Authorize]
public sealed class NotesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.NotesRead)]
    public async Task<ActionResult<IEnumerable<TimelineNote>>> GetAll([FromQuery] string? entityType, [FromQuery] string? entityId, CancellationToken ct)
        => Ok(await repo.GetNotesAsync(entityType, entityId, ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.NotesWrite)]
    public async Task<ActionResult<TimelineNote>> Create([FromBody] TimelineNote note, CancellationToken ct)
        => Ok(await repo.CreateNoteAsync(note, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.NotesDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteNoteAsync(id, ct) ? NoContent() : NotFound();
}
