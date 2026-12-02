using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { status = "healthy", service = "SamSync.Api", version = "2.0.0" });
}

[ApiController]
[Route("api/accounts")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class AccountsController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<Account>> GetAll() => Ok(store.Accounts);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public ActionResult<Account> Create([FromBody] Account account)
    {
        account.Id = string.IsNullOrWhiteSpace(account.Id) ? $"acc-{Guid.NewGuid():N}"[..12] : account.Id;
        store.Accounts.Insert(0, account);
        return CreatedAtAction(nameof(GetAll), new { id = account.Id }, account);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public ActionResult<Account> Update(string id, [FromBody] Account updated)
    {
        var idx = store.Accounts.FindIndex(a => a.Id == id);
        if (idx < 0) return NotFound();
        updated.Id = id;
        store.Accounts[idx] = updated;
        return Ok(updated);
    }
}

[ApiController]
[Route("api/renewals")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class RenewalsController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<AccountRenewal>> GetAll([FromQuery] string? accountId)
        => Ok(string.IsNullOrWhiteSpace(accountId)
            ? store.Renewals
            : store.Renewals.Where(r => r.AccountId == accountId));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public ActionResult<AccountRenewal> Create([FromBody] AccountRenewal renewal)
    {
        renewal.Id = string.IsNullOrWhiteSpace(renewal.Id) ? $"ren-{Guid.NewGuid():N}"[..12] : renewal.Id;
        store.Renewals.Insert(0, renewal);
        return Ok(renewal);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public ActionResult<AccountRenewal> Update(string id, [FromBody] AccountRenewal updated)
    {
        var idx = store.Renewals.FindIndex(r => r.Id == id);
        if (idx < 0) return NotFound();
        updated.Id = id;
        store.Renewals[idx] = updated;
        return Ok(updated);
    }
}

[ApiController]
[Route("api/consultancy")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class ConsultancyController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<ConsultancyProject>> GetAll() => Ok(store.Projects);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public ActionResult<ConsultancyProject> Create([FromBody] ConsultancyProject project)
    {
        project.Id = string.IsNullOrWhiteSpace(project.Id) ? $"prj-{Guid.NewGuid():N}"[..12] : project.Id;
        store.Projects.Insert(0, project);
        return CreatedAtAction(nameof(GetAll), new { id = project.Id }, project);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public ActionResult<ConsultancyProject> Update(string id, [FromBody] ConsultancyProject updated)
    {
        var idx = store.Projects.FindIndex(p => p.Id == id);
        if (idx < 0) return NotFound();
        updated.Id = id;
        store.Projects[idx] = updated;
        return Ok(updated);
    }
}

[ApiController]
[Route("api/tasks")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class TasksController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<ConsultancyTask>> GetAll() => Ok(store.Tasks);
}

[ApiController]
[Route("api/documents")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class DocumentsController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<SamDocument>> GetAll() => Ok(store.Documents);
}

[ApiController]
[Route("api/servers")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class ServersController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<MasterServer>> GetAll() => Ok(store.Servers);
}

[ApiController]
[Route("api/cases")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class CasesController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<SupportCase>> GetAll() => Ok(store.Cases);
}

[ApiController]
[Route("api/mappings")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class MappingsController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<ServiceNowAccountMapping>> GetAll() => Ok(store.Mappings);
}

[ApiController]
[Route("api/bugs")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class BugsController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<BugReport>> GetAll() => Ok(store.Bugs);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public ActionResult<BugReport> Create([FromBody] BugReport bug)
    {
        bug.Id = string.IsNullOrWhiteSpace(bug.Id) ? $"bug-{Guid.NewGuid():N}"[..12] : bug.Id;
        store.Bugs.Insert(0, bug);
        return Ok(bug);
    }
}

[ApiController]
[Route("api/features")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class FeaturesController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<FeatureRequest>> GetAll() => Ok(store.Features);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.BugsWrite)]
    public ActionResult<FeatureRequest> Create([FromBody] FeatureRequest feature)
    {
        feature.Id = string.IsNullOrWhiteSpace(feature.Id) ? $"ftr-{Guid.NewGuid():N}"[..12] : feature.Id;
        store.Features.Insert(0, feature);
        return Ok(feature);
    }
}

[ApiController]
[Route("api/users")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class UsersController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<AppUser>> GetAll() => Ok(store.Users);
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
public sealed class NotesController(InMemoryStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IEnumerable<TimelineNote>> GetAll([FromQuery] string? entityType, [FromQuery] string? entityId)
    {
        IEnumerable<TimelineNote> query = store.Notes;
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(n => n.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(n => n.EntityId == entityId);
        return Ok(query);
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public ActionResult<TimelineNote> Create([FromBody] TimelineNote note)
    {
        note.Id = string.IsNullOrWhiteSpace(note.Id) ? $"note-{Guid.NewGuid():N}"[..12] : note.Id;
        store.Notes.Insert(0, note);
        return Ok(note);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public IActionResult Delete(string id)
    {
        var removed = store.Notes.RemoveAll(n => n.Id == id);
        return removed > 0 ? NoContent() : NotFound();
    }
}
