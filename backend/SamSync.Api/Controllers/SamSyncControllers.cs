using SamSyncOrbit.SharedData;
using System.Text.Json;
using SamSyncOrbit.SharedData.Entities;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SamSyncOrbit.SharedData.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSync.Api.Services;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController(ISamSyncRepository repo, IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        // Signed-out callers (the sign-in page, probes, connection checks) only need to know it answers.
        // Every page that uses the rest is behind sign-in.
        if (User.Identity?.IsAuthenticated != true) return Ok(new { status = "healthy" });
        var (mode, dbOk) = await repo.GetHealthAsync(ct);
        var adminConsoleUrl = configuration["ADMIN_CONSOLE_URL"]?.Trim().TrimEnd('/');
        // Where ORBIT is, for the switcher on SAMSync's logo. Only a whole https address is passed on
        var orbitUrl = configuration["ORBIT_SITE_URL"]?.Trim().TrimEnd('/');
        if (!Uri.TryCreate(orbitUrl, UriKind.Absolute, out var orbitUri) || orbitUri.Scheme != Uri.UriSchemeHttps) orbitUrl = null;
        return Ok(new
        {
            status = "healthy",
            service = "SamSync.Api",
            version = "2.0.0",
            dataMode = mode,
            // Issue #140: which data the pages are showing, for SAMSync's demo banner.
            dataSource = HttpContext.RequestServices.GetService<ActiveDataMode>() is { IsResolved: true } active ? active.Current : DataModes.Live,
            dbConnected = dbOk,
            adminConsoleUrl = string.IsNullOrWhiteSpace(adminConsoleUrl) ? null : adminConsoleUrl,
            orbitUrl,
        });
    }
}

/// <summary>Issue #488: the values each admin-edited dropdown list offers now. Admins change them in the admin console.</summary>
[ApiController]
[Route("api/option-lists")]
[Authorize(Policy = AuthorizationPolicies.AccountsRead)]
public sealed class OptionListsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>> Get(CancellationToken ct) => Ok(await repo.GetOptionListsAsync(ct));
}

[ApiController]
[Route("api/accounts")]
[Authorize]
public sealed class AccountsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<Account>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("accounts", () => repo.GetAccountsAsync(ct), ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<Account>> Create([FromBody] Account account, CancellationToken ct)
    {
        account.ApplyMain(existing: null);
        var errors = AccountFieldOptions.Validate(account, existing: null, await repo.GetUsersAsync(ct));
        RefuseManagedServiceEdit(errors, account.IsManagedService, account.ManagedServiceType, false, null);
        account.ParentAccountId = account.ParentAccountId?.Trim() ?? string.Empty;
        if (AccountHierarchy.AccountParentError(string.Empty, account.ParentAccountId, ParentOf(await repo.GetAccountsAsync(ct))) is { } parentError)
            errors[nameof(Account.ParentAccountId)] = [parentError];
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));
        // A new account is never retired; that only happens through the retire endpoint.
        account.IsRetired = false;
        account.RetiredAt = account.RetiredBy = account.RetiredReason = null;

        var created = await repo.CreateAccountAsync(account, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<Account>> Update(string id, [FromBody] Account updated, CancellationToken ct)
    {
        var accounts = await repo.GetAccountsAsync(ct);
        var existing = accounts.FirstOrDefault(a => a.Id == id);
        if (existing is null) return NotFound();
        updated.ApplyMain(existing);
        var errors = AccountFieldOptions.Validate(updated, existing, await repo.GetUsersAsync(ct));
        RefuseManagedServiceEdit(errors, updated.IsManagedService, updated.ManagedServiceType, existing.IsManagedService, existing.ManagedServiceType);
        // Issue #556: checked against every live account. shortcut: two saves at the same moment could each pass and make a loop
        // between them; the page and tree reads stop at a loop, so add a database check if hierarchies start being edited heavily.
        updated.ParentAccountId = updated.ParentAccountId?.Trim() ?? string.Empty;
        if (updated.ParentAccountId != existing.ParentAccountId
            && AccountHierarchy.AccountParentError(id, updated.ParentAccountId, ParentOf(accounts)) is { } parentError)
            errors[nameof(Account.ParentAccountId)] = [parentError];
        // Issue #547: only a new value is checked, so a policy an Admin since removed still saves (and counts as none)
        updated.SlaPolicyId = updated.SlaPolicyId?.Trim() ?? string.Empty;
        if (updated.SlaPolicyId != existing.SlaPolicyId && updated.SlaPolicyId.Length > 0)
        {
            if (!updated.IsManagedService)
                errors[nameof(Account.SlaPolicyId)] = ["Only a managed service customer can have an SLA policy. Add the SAM Intelligence product first."];
            else if (!(await SlaPoliciesAsync(HttpContext.RequestServices, ct)).Any(p => p.Id.ToString() == updated.SlaPolicyId))
                errors[nameof(Account.SlaPolicyId)] = ["Pick one of the SLA policies."];
        }
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        var res = await repo.UpdateAccountAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    public const string ManagedServiceFollowsProduct = "Managed service follows the customer's SAM Intelligence product. Add or end it on the Products tab.";

    // db/163: the database works both fields out from the product, so a change sent here would be silently lost
    private static void RefuseManagedServiceEdit(IDictionary<string, string[]> errors, bool ticked, string? type, bool wasTicked, string? wasType)
    {
        if (ticked != wasTicked) errors[nameof(Account.IsManagedService)] = [ManagedServiceFollowsProduct];
        if ((type ?? string.Empty) != (wasType ?? string.Empty)) errors[nameof(Account.ManagedServiceType)] = [ManagedServiceFollowsProduct];
    }

    private static Dictionary<string, string> ParentOf(IEnumerable<Account> accounts) => accounts.ToDictionary(a => a.Id, a => a.ParentAccountId);

    /// <summary>Issue #547: the SLA policies a managed service account can pick. Empty without a database.</summary>
    [HttpGet("sla-policies")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<SlaPolicy>>> GetSlaPolicies(CancellationToken ct) => Ok(await SlaPoliciesAsync(HttpContext.RequestServices, ct));

    internal static async Task<IReadOnlyList<SlaPolicy>> SlaPoliciesAsync(IServiceProvider services, CancellationToken ct)
        => services.GetReferenceSamSyncDb() is { } db ? await SlaPolicy.ReadAsync(db, ct) : [];

    /// <summary>Issue #489: the account manager names already in use, for the type-ahead. A new name is still allowed.</summary>
    [HttpGet("account-managers")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<string>>> GetAccountManagers(CancellationToken ct) => Ok(await repo.GetAccountManagersAsync(ct));

    /// <summary>Issue #535: the ITXM Specialist names already in use, for the type-ahead. A new name is still allowed.</summary>
    [HttpGet("itxm-specialists")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<string>>> GetItxmSpecialists(CancellationToken ct) => Ok(await repo.GetItxmSpecialistsAsync(ct));

    /// <summary>Every spell a customer was HOT, newest first, for the HOT Customers page.</summary>
    [HttpGet("hot-history")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<HotCustomerPeriod>>> GetHotHistory(CancellationToken ct) => Ok(await repo.GetHotHistoryAsync(ct));

    /// <summary>Every account's health: ORBIT's score as ORBIT saved it, and SAMSync's warning signs (issue #172). Everyone can read it.</summary>
    [HttpGet("health")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<AccountHealth>>> GetHealth(CancellationToken ct) => Ok(await ComputeHealthAsync(null, ct));

    [HttpGet("{id}/health")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<AccountHealth>> GetAccountHealth(string id, CancellationToken ct)
        => (await ComputeHealthAsync(id, ct)).FirstOrDefault() is { } health ? Ok(health) : NotFound();

    private async Task<IReadOnlyList<AccountHealth>> ComputeHealthAsync(string? accountId, CancellationToken ct)
    {
        var accounts = (await repo.GetAccountsAsync(ct)).Where(a => accountId is null || a.Id == accountId).ToList();
        if (accounts.Count == 0) return [];
        var settings = HealthScoreSettings.Parse(await repo.GetAppSettingAsync(HealthScoreSettings.Key, ct));
        // One account: read only its rows
        var one = accountId is null ? null : accounts[0];
        return AccountHealthRules.Compute(accounts, await repo.GetCasesAsync(accountId: one?.Id, ct: ct), await repo.GetRenewalsAsync(accountId, ct),
            one is null ? await repo.GetContactsAsync(ct) : await repo.GetAccountContactsAsync(one.Id, ct),
            one is null ? await repo.GetHotHistoryAsync(ct) : await repo.GetAccountHotHistoryAsync(one.Id, ct),
            await repo.GetOrbitIndicatorRowsAsync(ct), settings, DateTimeOffset.UtcNow, await repo.GetLastTouchAsync(ct),
            one is null ? await repo.GetServersAsync(ct) : await repo.GetAccountServersAsync(one, ct));
    }

    /// <summary>
    /// ORBIT's technical health and engagement for this account, read from what ORBIT saved. SAMSync shows them
    /// as they are and never scores anything itself (db/017_orbit_account_indicators.sql).
    /// </summary>
    [HttpGet("{id}/orbit")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<OrbitIndicators>> GetOrbit(string id, CancellationToken ct)
    {
        var result = await repo.GetOrbitIndicatorsAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// The account's latest Snow Atlas reading, as the automation engine stored it (figures only, nothing scored here).
    /// </summary>
    [HttpGet("{id}/snow-atlas")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<SnowAtlasSummary>> GetSnowAtlas(string id, CancellationToken ct)
    {
        var result = await repo.GetSnowAtlasAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// The account's latest Snow License Manager (SLM / SPE) reading, as the automation engine stored it (figures only, nothing scored here).
    /// </summary>
    [HttpGet("{id}/snow-slm")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<SnowSlmSummary>> GetSnowSlm(string id, CancellationToken ct)
    {
        var result = await repo.GetSnowSlmAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>Deletes the account (Admins only). It disappears from SAMSync and ORBIT; the rows stay archived in the database.</summary>
    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteAccountAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();

    /// <summary>
    /// Retires the account when the customer leaves the service. It stays in SAMSync with all its data for
    /// reporting, marked Retired, and shows as inactive in ORBIT. Admin, Lead and CJT.
    /// </summary>
    [HttpPost("{id}/retire")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRetire)]
    public async Task<ActionResult<Account>> Retire(string id, [FromBody] RetireAccountRequest? body, CancellationToken ct)
    {
        var reason = body?.Reason?.Trim();
        if (reason is { Length: > MaxRetireReasonLength })
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(RetireAccountRequest.Reason)] = [$"The reason must be {MaxRetireReasonLength} characters or fewer."],
            }));
        }
        var res = await repo.SetAccountRetiredAsync(id, retired: true, reason, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    /// <summary>Brings a retired account back into service. Same roles as retiring.</summary>
    [HttpPost("{id}/reinstate")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRetire)]
    public async Task<ActionResult<Account>> Reinstate(string id, CancellationToken ct)
    {
        var res = await repo.SetAccountRetiredAsync(id, retired: false, reason: null, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    /// <summary>KEEP IN STEP with MAX_RETIRE_REASON_LENGTH in frontend/src/data/accountStatus.ts.</summary>
    public const int MaxRetireReasonLength = 500;
}

[ApiController]
[Route("api/data-quality")]
[Authorize(Policy = AuthorizationPolicies.DataQualityRead)]
public sealed class DataQualityController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DataQualityReport>> Get(CancellationToken ct) => Ok(await DataQuality.ReadAsync(repo, ct));
}

[ApiController]
[Route("api/renewals")]
[Authorize]
public sealed class RenewalsController(ISamSyncRepository repo) : ControllerBase
{
    /// <summary>Issue #136: the owner must be a Sync user; #486: one who can be assigned work, unless already the owner.</summary>
    private async Task CheckOwnerAsync(Dictionary<string, string[]> errors, string? ownerUserId, string? savedOwnerUserId, CancellationToken ct)
        => AccountFieldOptions.CheckAssignee(errors, nameof(AccountRenewal.OwnerUserId), ownerUserId, savedOwnerUserId, AccountFieldOptions.AssignableIds(await repo.GetUsersAsync(ct), TeamWork.Renewals));

    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.RenewalsRead)]
    public async Task<ActionResult<IEnumerable<AccountRenewal>>> GetAll([FromServices] CachedLists lists, [FromQuery] string? accountId, CancellationToken ct)
        // Cached before Shown, which hides the value per caller
        => Ok((accountId is null ? await lists.GetAsync("renewals", () => repo.GetRenewalsAsync(null, ct), ct) : await repo.GetRenewalsAsync(accountId, ct)).Select(Shown).ToList());

    /// <summary>Issue #549: a renewal's value is for finance roles, like consultancy revenue. Others get null and can't change it.</summary>
    private bool CanSeeValue => FinanceAccess.Allowed(User);
    private AccountRenewal Shown(AccountRenewal r) => CanSeeValue ? r : r.WithoutValue();

    /// <summary>
    /// Issue #549: the renewals ending in the next <paramref name="months"/> months, each with its value at risk and days to decide,
    /// weighted by ORBIT's band for the customer, with best and worst cases. One account's when <paramref name="accountId"/> is given.
    /// </summary>
    [HttpGet("forecast")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsRead)]
    public async Task<ActionResult<RenewalForecastSummary>> Forecast([FromQuery] string? accountId, CancellationToken ct, [FromQuery] int months = 12)
    {
        if (!CanSeeValue) return Forbid();
        if (months is < 1 or > 36) return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["months"] = ["months must be between 1 and 36."] }));
        var settings = HealthScoreSettings.Parse(await repo.GetAppSettingAsync(HealthScoreSettings.Key, ct));
        var renewals = await repo.GetRenewalsAsync(accountId, ct);
        // Across every customer it's what our contracts are worth. A customer's own page lists their licences too
        if (string.IsNullOrEmpty(accountId)) renewals = [.. renewals.Where(r => !r.FromConnector)];
        return Ok(RenewalForecast.Compute(renewals, await repo.GetOrbitIndicatorRowsAsync(ct), settings,
            LondonClock.Today(), months));
    }

    /// <summary>The services a renewal can be for. An admin sets them up in ORBIT.</summary>
    [HttpGet("services")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsRead)]
    public async Task<ActionResult<IEnumerable<ServiceOption>>> Services(CancellationToken ct) => Ok(await repo.GetServicesAsync(ct));

    private async Task<HashSet<string>> ServiceIds(CancellationToken ct) => (await repo.GetServicesAsync(ct)).Select(s => s.Id).ToHashSet();

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.RenewalsWrite)]
    public async Task<ActionResult<AccountRenewal>> Create([FromBody] AccountRenewal renewal, CancellationToken ct)
    {
        var errors = AccountFieldOptions.ValidateRenewal(renewal, existing: null, (await repo.GetAccountsAsync(ct)).Select(a => a.Id).ToHashSet(), await repo.GetOptionListsAsync(ct), await ServiceIds(ct));
        await CheckOwnerAsync(errors, renewal.OwnerUserId, null, ct);
        await CheckProducts(errors, renewal, renewal.AccountId, [], ct);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));
        if (!CanSeeValue) renewal.RenewalValue = null;

        return Ok(Shown(await repo.CreateRenewalAsync(renewal, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct)));
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsWrite)]
    public async Task<ActionResult<AccountRenewal>> Update(string id, [FromBody] AccountRenewal updated, CancellationToken ct)
    {
        var existing = (await repo.GetRenewalsAsync(null, ct)).FirstOrDefault(r => r.Id == id);
        if (existing is null) return NotFound();
        updated.KeepOmittedProducts(existing);
        var errors = AccountFieldOptions.ValidateRenewal(updated, existing, lists: await repo.GetOptionListsAsync(ct), services: await ServiceIds(ct));
        await CheckOwnerAsync(errors, updated.OwnerUserId, existing.OwnerUserId, ct);
        await CheckProducts(errors, updated, existing.AccountId, existing.ApplicableProductIds, ct);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));
        // Keep the saved value: this user was sent null and must not wipe it
        if (!CanSeeValue) updated.RenewalValue = existing.RenewalValue;

        var res = await repo.UpdateRenewalAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(Shown(res));
    }

    private async Task CheckProducts(Dictionary<string, string[]> errors, AccountRenewal renewal, string accountId,
        IEnumerable<string> alreadyLinked, CancellationToken ct)
    {
        var allowed = (await repo.GetAccountProductsAsync(ct)).Where(p => p.AccountId == accountId).Select(p => p.Id)
            .Concat(alreadyLinked).ToHashSet();
        var error = AccountItemValidation.ValidateRenewalProducts(renewal, allowed);
        if (error is not null) errors[nameof(AccountRenewal.ProductAllocations)] = [error];
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteRenewalAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/consultancy")]
[Authorize]
[SowRefusals]
public sealed class ConsultancyController(ISamSyncRepository repo) : ControllerBase
{
    // Revenue and gross profit are for finance roles (FinanceAccess). Other roles get them as 0 and can't change them.
    private bool CanSeeFinance => FinanceAccess.Allowed(User);

    // A copy, so the in-memory store's own objects are never changed.
    private ConsultancyProject Shown(ConsultancyProject p) => CanSeeFinance ? p : new ConsultancyProject
    {
        Id = p.Id, ProjectName = p.ProjectName, AccountId = p.AccountId, AccountName = p.AccountName,
        Consultant = p.Consultant, ConsultantUserId = p.ConsultantUserId, Cjt = p.Cjt, CjtUserId = p.CjtUserId, Status = p.Status, WorkType = p.WorkType, EstimatedHours = p.EstimatedHours,
        Chargeable = p.Chargeable, Invoiced = p.Invoiced, OrderReference = p.OrderReference,
        PurchaseOrderReference = p.PurchaseOrderReference, StatementOfWorkName = p.StatementOfWorkName,
        BookedDate = p.BookedDate, DueDate = p.DueDate, WaitingOn = p.WaitingOn, Description = p.Description,
        SowRequired = p.SowRequired, SowState = p.SowState, TaskTemplateId = p.TaskTemplateId,
        Time = p.Time, ConsultantNeedsReplacing = p.ConsultantNeedsReplacing, CjtNeedsReplacing = p.CjtNeedsReplacing,
        ConsultantReplaceReason = p.ConsultantReplaceReason, CjtReplaceReason = p.CjtReplaceReason,
    };

    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyRead)]
    public async Task<ActionResult<IEnumerable<ConsultancyProject>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        // Cached before Shown, which hides finance per caller
        => Ok((await lists.GetAsync("consultancy", () => repo.GetProjectsAsync(ct), ct)).Select(Shown).ToList());

    /// <summary>
    /// Issue #654: a case from a project or one of its tasks, for Consultants too (they can't otherwise raise cases).
    /// The customer comes from the project. A Sync case only: nothing is sent to ServiceNow.
    /// </summary>
    [HttpPost("{id}/cases")]
    [Authorize(Policy = AuthorizationPolicies.ProjectCasesCreate)]
    public async Task<ActionResult<SupportCase>> CreateCase(string id, [FromBody] SupportCase request, CancellationToken ct)
    {
        var project = (await repo.GetProjectsAsync(ct)).FirstOrDefault(p => p.Id == id);
        if (project is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.ShortDescription)) return BadRequest(new { error = "Give the case a short description." });
        var created = await repo.CreateCaseAsync(new SupportCase
        {
            ConsultancyProjectId = project.Id,
            AccountId = project.AccountId,
            AccountName = project.AccountName,
            ShortDescription = request.ShortDescription.Trim(),
            Description = request.Description?.Trim(),
            Priority = request.Priority is "P1" or "P2" or "P4" ? request.Priority : "P3",
            State = "Open",
            IsActive = true,
        }, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    /// <summary>Issue #547: the task lists Admins keep for each offering; the page adds a picked one's tasks to a new project. Empty without a database.</summary>
    [HttpGet("templates")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyRead)]
    public async Task<ActionResult<IEnumerable<ProjectTemplate>>> GetTemplates(CancellationToken ct)
        => Ok(HttpContext.RequestServices.GetReferenceSamSyncDb() is { } db ? await ProjectTemplate.ReadAsync(db, ct) : []);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<ActionResult<ConsultancyProject>> Create([FromBody] ConsultancyProject project, CancellationToken ct)
    {
        var errors = AccountFieldOptions.ValidateProject(project, existing: null, (await repo.GetAccountsAsync(ct)).Select(a => a.Id).ToHashSet());
        var users = await repo.GetUsersAsync(ct);
        AccountFieldOptions.CheckAssignee(errors, nameof(ConsultancyProject.ConsultantUserId), project.ConsultantUserId, null, AccountFieldOptions.AssignableIds(users, TeamWork.Projects));
        AccountFieldOptions.CheckAssignee(errors, nameof(ConsultancyProject.CjtUserId), project.CjtUserId, null, AccountFieldOptions.AssignableIds(users, TeamWork.ProjectCjt));
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));
        if (!CanSeeFinance)
        {
            project.Revenue = 0;
            project.GrossProfit = 0;
        }
        var created = await repo.CreateProjectAsync(project, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, Shown(created));
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<ActionResult<ConsultancyProject>> Update(string id, [FromBody] ConsultancyProject updated, CancellationToken ct)
    {
        var existing = (await repo.GetProjectsAsync(ct)).FirstOrDefault(p => p.Id == id);
        if (existing is null) return NotFound();
        var errors = AccountFieldOptions.ValidateProject(updated, existing);
        var users = await repo.GetUsersAsync(ct);
        AccountFieldOptions.CheckAssignee(errors, nameof(ConsultancyProject.ConsultantUserId), updated.ConsultantUserId, existing.ConsultantUserId, AccountFieldOptions.AssignableIds(users, TeamWork.Projects));
        AccountFieldOptions.CheckAssignee(errors, nameof(ConsultancyProject.CjtUserId), updated.CjtUserId, existing.CjtUserId, AccountFieldOptions.AssignableIds(users, TeamWork.ProjectCjt));
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));
        if (!CanSeeFinance)
        {
            // Keep the saved figures: this user was sent 0s and must not overwrite them.
            updated.Revenue = existing.Revenue;
            updated.GrossProfit = existing.GrossProfit;
        }
        var res = await repo.UpdateProjectAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(Shown(res));
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteProjectAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

/// <summary>Body of POST /api/tasks/bulk. A field left out is not changed.</summary>
public sealed record BulkTaskRequest(IReadOnlyList<string>? Ids, string? Status, string? AssignedUserId, string? BookedDate);

[ApiController]
[Route("api/tasks")]
[Authorize]
[SowRefusals]
public sealed class TasksController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.TasksRead)]
    public async Task<ActionResult<IEnumerable<ConsultancyTask>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("tasks", () => repo.GetTasksAsync(ct), ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<ActionResult<ConsultancyTask>> Create([FromBody] ConsultancyTask task, CancellationToken ct)
    {
        if (AccountFieldOptions.AssigneeErrors(nameof(ConsultancyTask.AssignedUserId), task.AssignedUserId, null, await repo.GetUsersAsync(ct), TeamWork.Tasks) is { Count: > 0 } errors) return ValidationProblem(new ValidationProblemDetails(errors));
        if (task.ActualHours is < 0 or > ProjectTime.MostTaken)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [nameof(ConsultancyTask.ActualHours)] = [ProjectTime.TakenRange] }));
        var created = await repo.CreateTaskAsync(task, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<ActionResult<ConsultancyTask>> Update(string id, [FromBody] ConsultancyTask updated, CancellationToken ct)
    {
        var existing = (await repo.GetTasksAsync(ct)).FirstOrDefault(t => t.Id == id);
        if (existing is null) return NotFound();
        if (AccountFieldOptions.AssigneeErrors(nameof(ConsultancyTask.AssignedUserId), updated.AssignedUserId, existing.AssignedUserId, await repo.GetUsersAsync(ct), TeamWork.Tasks) is { Count: > 0 } errors) return ValidationProblem(new ValidationProblemDetails(errors));
        if (AccountFieldOptions.ValidateTask(updated, existing) is { Count: > 0 } taskErrors) return ValidationProblem(new ValidationProblemDetails(taskErrors));
        var res = await repo.UpdateTaskAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    /// <summary>Issue #664: the same status, assignee or booked date on many tasks. The single edit's rules, all or nothing, audited per task.</summary>
    [HttpPost("bulk")]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<ActionResult<IEnumerable<ConsultancyTask>>> BulkUpdate([FromBody] BulkTaskRequest request, CancellationToken ct)
    {
        var ids = (request.Ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToList();
        if (ids.Count == 0 || ids.Count > BulkUpdateController.MaxRecords) return BadRequest(new { error = $"Pick between 1 and {BulkUpdateController.MaxRecords} tasks." });
        // Blank means "leave as it is"
        if (string.IsNullOrEmpty(request.Status) && string.IsNullOrEmpty(request.AssignedUserId) && string.IsNullOrEmpty(request.BookedDate))
            return BadRequest(new { error = "Pick a change to make." });

        var users = await repo.GetUsersAsync(ct);
        var byId = (await repo.GetTasksAsync(ct)).ToDictionary(t => t.Id);
        var writes = new List<ConsultancyTask>();
        var failures = new List<string>();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var existing))
            {
                failures.Add("A task was not found. It may have been deleted.");
                continue;
            }
            // A copy, so nothing changes until every task has passed
            var updated = JsonSerializer.Deserialize<ConsultancyTask>(JsonSerializer.Serialize(existing))!;
            if (!string.IsNullOrEmpty(request.Status)) updated.Status = request.Status;
            if (!string.IsNullOrEmpty(request.AssignedUserId)) updated.AssignedUserId = request.AssignedUserId;
            if (!string.IsNullOrEmpty(request.BookedDate)) updated.BookedDate = request.BookedDate;
            var errors = AccountFieldOptions.AssigneeErrors(nameof(ConsultancyTask.AssignedUserId), updated.AssignedUserId, existing.AssignedUserId, users, TeamWork.Tasks)
                .Concat(AccountFieldOptions.ValidateTask(updated, existing)).SelectMany(e => e.Value).ToList();
            if (errors.Count > 0) failures.Add($"{existing.TaskName}: {string.Join(" ", errors)}");
            else writes.Add(updated);
        }
        if (failures.Count > 0) return BadRequest(new { error = $"Nothing was saved. {string.Join(" ", failures.Distinct().Take(5))}" });

        var actor = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        var saved = new List<ConsultancyTask>();
        var done = await repo.InTransactionAsync(async () =>
        {
            saved.Clear();
            foreach (var task in writes)
            {
                if (await repo.UpdateTaskAsync(task.Id, task, actor, ct) is not { } result) return false;
                saved.Add(result);
            }
            return true;
        }, ct);
        return done ? Ok(saved) : Conflict(new { error = "A task was removed while saving, so nothing was saved." });
    }

    [HttpPost("{id}/confirm")]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<ActionResult<ConsultancyTask>> Confirm(string id, CancellationToken ct)
        => await repo.ConfirmTaskAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) is { } task ? Ok(task) : NotFound();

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
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<ActionResult<IEnumerable<SamDocument>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("documents", () => repo.GetDocumentsAsync(ct), ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<ActionResult<SamDocument>> Create([FromBody] SamDocument document, CancellationToken ct)
    {
        if (DocumentContentMapper.Validate(document) is { } createError) return BadRequest(new { error = createError });
        if (AccountFieldOptions.AssigneeErrors(nameof(SamDocument.ConsultantUserId), document.ConsultantUserId, null, await repo.GetUsersAsync(ct), TeamWork.Projects) is { Count: > 0 } errors) return ValidationProblem(new ValidationProblemDetails(errors));
        // Issue #410: the account is found by id, else by name, and never guessed.
        var accounts = await repo.GetAccountsAsync(ct);
        if (!accounts.Any(a => a.Id == document.AccountId || (string.IsNullOrEmpty(document.AccountId) && a.Name == document.AccountName)))
            return BadRequest(new { error = "That customer doesn't exist." });
        if (string.Equals(document.Status, "Final", StringComparison.OrdinalIgnoreCase) &&
            await SowApprovalPolicy.IsSowAsync(HttpContext?.RequestServices, document.Format, document.TemplateId, ct))
        {
            var approvalSettings = await SowApprovalPolicy.ReadAsync(HttpContext?.RequestServices, null, ct);
            // Only generating the Final PDF checks that nothing is left blank (#202), so a SOW is issued no other way.
            return Conflict(new { error = approvalSettings.RequireApprovalForFinal ? SowApprovalPolicy.FinalRequiresApprovalError : SowApprovalPolicy.IssueByPdfError });
        }
        var created = await repo.CreateDocumentAsync(document, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<ActionResult<SamDocument>> Update(string id, [FromBody] SamDocument updated, CancellationToken ct)
    {
        if (DocumentContentMapper.Validate(updated) is { } updateError) return BadRequest(new { error = updateError });
        var saved = (await repo.GetDocumentsAsync(ct)).FirstOrDefault(d => d.Id == id);
        if (AccountFieldOptions.AssigneeErrors(nameof(SamDocument.ConsultantUserId), updated.ConsultantUserId, saved?.ConsultantUserId, await repo.GetUsersAsync(ct), TeamWork.Projects) is { Count: > 0 } errors) return ValidationProblem(new ValidationProblemDetails(errors));
        if (string.Equals(updated.Status, "Final", StringComparison.OrdinalIgnoreCase) &&
            saved is { FrozenSnapshotId: null } &&
            !string.Equals(saved.Status, "Final", StringComparison.OrdinalIgnoreCase) &&
            (await SowApprovalPolicy.IsSowAsync(HttpContext?.RequestServices, updated.Format, updated.TemplateId, ct) ||
             await SowApprovalPolicy.IsSowAsync(HttpContext?.RequestServices, saved.Format, saved.TemplateId, ct)))
        {
            var approvalSettings = await SowApprovalPolicy.ReadAsync(HttpContext?.RequestServices, null, ct);
            // Only generating the Final PDF checks that nothing is left blank (#202), so a SOW is issued no other way.
            return Conflict(new { error = approvalSettings.RequireApprovalForFinal ? SowApprovalPolicy.FinalRequiresApprovalError : SowApprovalPolicy.IssueByPdfError });
        }
        var res = await repo.UpdateDocumentAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Status switch
        {
            DocumentMutationStatus.NotFound => NotFound(),
            DocumentMutationStatus.FrozenConflict => Conflict(new
            {
                error = "Document is frozen at a Final snapshot. Create a new revision before editing.",
                frozenSnapshotId = res.FrozenSnapshotId
            }),
            DocumentMutationStatus.InReview => Conflict(new { error = "The document is with a reviewer. It can be edited again once it's approved or returned." }),
            _ => Ok(res.Document)
        };
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var status = await repo.DeleteDocumentAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return status switch
        {
            DocumentMutationStatus.NotFound => NotFound(),
            DocumentMutationStatus.FrozenConflict => Conflict(new
            {
                error = "Document is frozen at a Final snapshot and cannot be deleted. Create a new revision first."
            }),
            DocumentMutationStatus.Issued => Conflict(new { error = "This document has been issued as a Final version, so it's kept as the record of what was sent and can't be deleted." }),
            _ => NoContent()
        };
    }

    /// <summary>Issue #434: which advice items have a ServiceNow case request, and the customer's ServiceNow account.</summary>
    [HttpGet("{id}/advice-cases")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> AdviceCases(string id, CancellationToken ct)
        => await repo.GetAdviceCasesAsync(id, ct) is { } cases ? Ok(cases) : NotFound();

    /// <summary>Issue #434: "Create case" on an advice item. Kept as 'NotSent' on the outbound list, the same way as ORBIT's. Nothing is sent.</summary>
    [HttpPost("{id}/advice/{recommendationId}/case")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> RaiseAdviceCase(string id, string recommendationId, [FromBody] AdviceCaseRequest request, CancellationToken ct)
    {
        if (HttpContext.RequestServices.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true })
            return Conflict(new { error = "Cases can only be raised from live data." });
        if (ValidateAdviceCase(request) is { } error) return BadRequest(new { error });
        var res = await repo.RaiseAdviceCaseAsync(id, recommendationId, request, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Item is { } item ? Ok(item) : res.StatusCode == 404 ? NotFound() : StatusCode(res.StatusCode, new { error = res.Error });
    }

    // The same limits and rules as a case raised in ORBIT (Ready in OrbitStore.cs)
    public static string? ValidateAdviceCase(AdviceCaseRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.ShortDescription) || r.ShortDescription.Trim().Length > 160) return "Give the case a subject of up to 160 characters.";
        if (string.IsNullOrWhiteSpace(r.Details) || r.Details.Trim().Length > 4000) return "Write a message to the customer of up to 4000 characters.";
        if (r.Priority is null || !CaseRaising.Priorities.Contains(r.Priority)) return "Pick a priority from the list.";
        if (!CaseCategories.IsValid(r.Category, r.Subcategory)) return "Pick a category and subcategory from the list.";
        return CaseRaising.MentionsHealthScore(r.ShortDescription, r.Details) ? CaseRaising.HealthScoreRefused : null;
    }
}

[ApiController]
[Route("api/servers")]
[Authorize]
public sealed class ServersController(ISamSyncRepository repo, IConfiguration config) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ServersRead)]
    public async Task<ActionResult<IEnumerable<MasterServer>>> GetAll(CancellationToken ct) => Ok(await repo.GetServersAsync(ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ServersWrite)]
    public async Task<ActionResult<MasterServer>> Create([FromBody] MasterServer server, CancellationToken ct)
    {
        if (ServerValidation.Validate(server, isCreate: true) is { } error) return BadRequest(new { error });
        var res = await repo.CreateServerAsync(server, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return ToResult(res, created: true);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ServersWrite)]
    public async Task<ActionResult<MasterServer>> Update(string id, [FromBody] MasterServer updated, CancellationToken ct)
    {
        if (ServerValidation.Validate(updated, isCreate: false) is { } error) return BadRequest(new { error });
        var res = await repo.UpdateServerAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return ToResult(res, created: false);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ServersDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteServerAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();

    [HttpPost("heartbeat")]
    [AlwaysLiveData]
    [Authorize(Policy = AuthorizationPolicies.ServersHeartbeat)]
    public async Task<ActionResult<MasterServer>> Heartbeat([FromBody] ServerHeartbeatRequest heartbeat, [FromServices] MonitorUpdates updates, CancellationToken ct)
    {
        // A monitor's own sign-in reports for its server and no other. The refusal is kept on that server, not the one it named
        if (User.FindFirstValue(ApiClientAuthService.ServerIdClaim) is { } bound
            && !string.Equals(bound, heartbeat.ServerId?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            await repo.RecordHeartbeatRejectionAsync(new ServerHeartbeatRequest { ServerId = bound }, ServerMonitorRules.WrongServer, ct);
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ServerMonitorRules.WrongServer });
        }
        if (ServerMonitorRules.Validate(heartbeat) is { } error)
        {
            if (heartbeat is not null) await repo.RecordHeartbeatRejectionAsync(heartbeat, error, ct);
            return BadRequest(new { error });
        }
        var res = await repo.RecordServerHeartbeatAsync(heartbeat, ct);
        // Update and settings state is taken only from the server's own sign-in, so nothing else can claim a release is healthy (#755)
        if (res.Status == ServerMutationStatus.Success && Guid.TryParse(User.FindFirstValue(ApiClientAuthService.ServerIdClaim), out var own))
            await updates.RecordReportAsync(own, heartbeat, ct);
        return ToResult(res, created: false);
    }

    [HttpGet("{id}/history")]
    [Authorize(Policy = AuthorizationPolicies.ServersRead)]
    public async Task<ActionResult<IEnumerable<ServerHistoryDay>>> History(string id, CancellationToken ct) => Ok(await repo.GetServerHistoryAsync(id, ct));

    [HttpGet("{id}/agent-config")]
    [Authorize(Policy = AuthorizationPolicies.ServersRead)]
    public async Task<ActionResult<SyncMonitorSetupBundle>> GetAgentConfig(string id, CancellationToken ct)
    {
        var server = await repo.GetServerAsync(id, ct);
        if (server is null) return NotFound();
        // The public site, not this request's host: behind the site proxy that is the API's internal address
        var baseUrl = AccountLinks.SiteUrl(config);
        if (baseUrl is null) return Conflict(new { error = $"Sync's web address ({AccountLinks.SiteUrlSetting}) isn't set, so no agent config can be made." });
        return Ok(ServerMonitorRules.BuildSetupBundle(server, baseUrl));
    }

    private static readonly JsonSerializerOptions SetupFileJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>The agent config plus a new heartbeat-only sign-in for this server; any older one stops. The secret is in this file only.</summary>
    [HttpPost("{id}/monitor-setup")]
    [Authorize(Policy = AuthorizationPolicies.ServersWrite)]
    public async Task<IActionResult> MonitorSetup(string id, CancellationToken ct)
    {
        if (User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Only a signed-in person can make a monitor setup file." });
        // API clients are read from live data only, so a demo server's sign-in would never work
        if (HttpContext.RequestServices.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true })
            return Conflict(new { error = "Monitor setup files can only be made from live data." });
        var server = await repo.GetServerAsync(id, ct);
        if (server is null) return NotFound();
        var baseUrl = AccountLinks.SiteUrl(config);
        if (baseUrl is null) return Conflict(new { error = $"Sync's web address ({AccountLinks.SiteUrlSetting}) isn't set, so no setup file can be made." });

        // The same shape of id and secret, and the same hash, as the admin console's API Access page
        var secret = "sam_sec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var client = new SharedApiClient
        {
            Id = Guid.NewGuid(),
            ServerId = server.Id,
            Name = $"Monitor for {server.ServerName}",
            Description = "Made in Estate health. Can only report for this server.",
            ClientId = "sam_cli_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
            SecretPrefix = secret[..14],
            SecretHash = PasswordHashing.HashPassword(secret),
            PermissionsJson = UnifiedApiPermissionCatalog.SerializePermissions(new Dictionary<string, string> { ["servers_heartbeat"] = "read" }),
            CreatedByEmail = User.FindFirstValue(ClaimTypes.Email),
        };
        await repo.ReplaceMonitorClientAsync(client, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);

        var bundle = ServerMonitorRules.BuildSetupBundle(server, baseUrl);
        bundle.Monitor.ClientId = client.ClientId;
        bundle.Monitor.ClientSecret = secret;
        var safeName = Regex.Replace(server.ServerName, "[^a-zA-Z0-9._-]+", "-");
        Response.Headers.CacheControl = "no-store";
        return File(JsonSerializer.SerializeToUtf8Bytes(bundle, SetupFileJson), "application/json", $"sync-monitor-{safeName}.json");
    }

    private ActionResult<MasterServer> ToResult(ServerMutationResult res, bool created) => res.Status switch
    {
        ServerMutationStatus.NotFound => NotFound(),
        ServerMutationStatus.NameTaken => Conflict(new { error = "Another server already has that name." }),
        ServerMutationStatus.WrongCustomer => Conflict(new { error = ServerMonitorRules.WrongCustomer }),
        ServerMutationStatus.AccountNotFound => BadRequest(new { error = "That customer doesn't exist." }),
        _ when created => CreatedAtAction(nameof(GetAll), new { id = res.Server!.Id }, res.Server),
        _ => Ok(res.Server)
    };
}

[ApiController]
[Route("api/estate-health")]
[Authorize(Policy = AuthorizationPolicies.ServersRead)]
public sealed class EstateHealthController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<EstateHealthResponse>> Get(CancellationToken ct)
        => Ok(await repo.GetEstateHealthAsync(ct));
}

/// <summary>Customer contacts. They are account data, so they use the account policies.</summary>
[ApiController]
[Route("api/contacts")]
[Authorize]
public sealed class ContactsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<AccountContact>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("contacts", () => repo.GetContactsAsync(ct), ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountContact>> Create([FromBody] AccountContact contact, CancellationToken ct)
    {
        if (AccountItemValidation.ValidateContact(contact) is { } error) return BadRequest(new { error });
        if (await ReportsToErrorAsync(string.Empty, contact, ct) is { } reportsToError) return BadRequest(new { error = reportsToError });
        var res = await repo.CreateContactAsync(contact, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Status switch
        {
            AccountItemMutationStatus.AccountNotFound => BadRequest(new { error = "That customer doesn't exist." }),
            _ => CreatedAtAction(nameof(GetAll), new { id = res.Contact!.Id }, res.Contact)
        };
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountContact>> Update(string id, [FromBody] AccountContact updated, CancellationToken ct)
    {
        var saved = (await repo.GetContactsAsync(ct)).FirstOrDefault(c => c.Id == id)?.AccountPermission;
        if (AccountItemValidation.ValidateContact(updated, saved) is { } error) return BadRequest(new { error });
        if (await ReportsToErrorAsync(id, updated, ct) is { } reportsToError) return BadRequest(new { error = reportsToError });
        var res = await repo.UpdateContactAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Status == AccountItemMutationStatus.NotFound ? NotFound() : Ok(res.Contact);
    }

    /// <summary>Issue #556: who the contact reports to must be a contact on the same account and mustn't make a loop. Only a new value
    /// is checked, against the account the contact is saved on (a contact never moves account).</summary>
    private async Task<string?> ReportsToErrorAsync(string id, AccountContact contact, CancellationToken ct)
    {
        contact.ReportsToContactId = contact.ReportsToContactId?.Trim() ?? string.Empty;
        var all = await repo.GetContactsAsync(ct);
        var existing = all.FirstOrDefault(c => c.Id == id);
        if (existing is not null && existing.ReportsToContactId == contact.ReportsToContactId) return null;
        var accountId = existing?.AccountId ?? contact.AccountId;
        return AccountHierarchy.ReportsToError(id, contact.ReportsToContactId,
            all.Where(c => c.AccountId == accountId).ToDictionary(c => c.Id, c => c.ReportsToContactId));
    }

    /// <summary>
    /// Issue #180: removes the contact from the account by archiving it, never deleting it. Archiving is retiring, so CJT may (owner
    /// decision). The reason is optional and audited.
    /// </summary>
    [HttpPost("{id}/archive")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Archive(string id, [FromBody] RetireAccountRequest? body, CancellationToken ct)
    {
        if (body?.Reason?.Length > 500) return BadRequest(new { error = "The reason can be up to 500 characters." });
        return await repo.RemoveContactAsync(id, body?.Reason, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? Ok(new { archived = true }) : NotFound();
    }
}

/// <summary>Products an account has bought (licences and SIM connectors), shown on a document's Connectors tab.</summary>
[ApiController]
[Route("api/account-products")]
[Authorize]
public sealed class AccountProductsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<ActionResult<IEnumerable<AccountProduct>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("account-products", () => repo.GetAccountProductsAsync(ct), ct));

    /// <summary>The products offered in the Product Name dropdown.</summary>
    [HttpGet("catalog")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public ActionResult<IEnumerable<CatalogProduct>> GetCatalog() => Ok(ProductCatalog.Products);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountProduct>> Create([FromBody] AccountProduct product, CancellationToken ct)
    {
        if (AccountItemValidation.ValidateProduct(product) is { } error) return BadRequest(new { error });
        if (ApplyCatalog(product, existingName: null) is { } catalogError) return BadRequest(new { error = catalogError });
        var res = await repo.CreateAccountProductAsync(product, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Status switch
        {
            AccountItemMutationStatus.AccountNotFound => BadRequest(new { error = "That customer doesn't exist." }),
            _ => CreatedAtAction(nameof(GetAll), new { id = res.Product!.Id }, res.Product)
        };
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountProduct>> Update(string id, [FromBody] AccountProduct updated, CancellationToken ct)
    {
        if (AccountItemValidation.ValidateProduct(updated) is { } error) return BadRequest(new { error });
        var existing = (await repo.GetAccountProductsAsync(ct)).FirstOrDefault(p => p.Id == id);
        if (existing is null) return NotFound();
        if (ApplyCatalog(updated, existing.ProductName) is { } catalogError) return BadRequest(new { error = catalogError });
        var res = await repo.UpdateAccountProductAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Status == AccountItemMutationStatus.NotFound ? NotFound() : Ok(res.Product);
    }

    /// <summary>Ends a SAM Intelligence line; it stays as history. A change is ending it and adding a new one.</summary>
    [HttpPost("{id}/end")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<ActionResult<AccountProduct>> End(string id, CancellationToken ct)
    {
        var existing = (await repo.GetAccountProductsAsync(ct)).FirstOrDefault(p => p.Id == id);
        if (existing is null) return NotFound();
        if (existing.ProductName != ProductCatalog.SamIntelligence) return BadRequest(new { error = "Only SAM Intelligence can be ended here." });
        if (existing.EndedAt is not null) return BadRequest(new { error = "It has already ended." });
        var res = await repo.EndAccountProductAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.Status == AccountItemMutationStatus.NotFound ? NotFound() : Ok(res.Product);
    }

    /// <summary>
    /// The product must come from the catalogue, which also sets its product set and vendor. A product
    /// added before the dropdown existed can still be edited if its name is sent back unchanged.
    /// </summary>
    private static string? ApplyCatalog(AccountProduct product, string? existingName)
    {
        var name = product.ProductName.Trim();
        if (ProductCatalog.Find(name) is { } match)
        {
            product.ProductName = match.ProductName;
            product.ProductSet = match.ProductSet;
            product.ProductVendor = match.ProductVendor;
            return null;
        }

        return existingName is not null && name == existingName.Trim()
            ? null
            : "Pick a product from the product list.";
    }
}

[ApiController]
[Route("api/cases")]
[Authorize]
public sealed class CasesController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<ActionResult<IEnumerable<SupportCase>>> GetAll(
        [FromServices] CachedLists lists,
        CancellationToken ct,
        // Open cases plus those closed in this many days; every case when left out
        [FromQuery, System.ComponentModel.DataAnnotations.Range(0, 36500)] int? closedSinceDays = null,
        [FromQuery] string? accountId = null)
        => Ok(accountId is null
            ? await lists.GetAsync("cases", () => repo.GetCasesAsync(closedSinceDays, null, ct), ct, closedSinceDays?.ToString())
            : await repo.GetCasesAsync(closedSinceDays, accountId, ct));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<ActionResult<SupportCase>> Create([FromBody] SupportCase supportCase, CancellationToken ct)
    {
        if (AccountFieldOptions.AssigneeErrors(nameof(SupportCase.AssignedUserId), supportCase.AssignedUserId, null, await repo.GetUsersAsync(ct), TeamWork.Cases) is { Count: > 0 } errors) return ValidationProblem(new ValidationProblemDetails(errors));
        // The project link is only set by POST /api/consultancy/{id}/cases, which has its own roles
        supportCase.ConsultancyProjectId = null;
        var created = await repo.CreateCaseAsync(supportCase, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return CreatedAtAction(nameof(GetAll), new { id = created.Id }, created);
    }

    /// <summary>Issue #141: the fixed list of support categories.</summary>
    [HttpGet("categories")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public IActionResult Categories()
        => Ok(CaseCategories.All.Select(c => new { category = c.Category, subcategories = c.Subcategories }));

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<ActionResult<SupportCase>> Update(string id, [FromBody] SupportCase updated, CancellationToken ct)
    {
        if (ValidateUpdate(updated) is { } error) return BadRequest(new { error });
        var existing = await repo.GetCaseAsync(id, ct);
        if (existing is null) return NotFound();
        if (CaseRules.SyncOwnedChange(existing, updated) is { } synced) return BadRequest(new { error = synced });
        if (AccountFieldOptions.AssigneeErrors(nameof(SupportCase.AssignedUserId), updated.AssignedUserId, existing.AssignedUserId, await repo.GetUsersAsync(ct), TeamWork.Cases) is { Count: > 0 } errors) return ValidationProblem(new ValidationProblemDetails(errors));
        var res = await repo.UpdateCaseAsync(id, updated, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res is null ? NotFound() : Ok(res);
    }

    /// <summary>Shared with the bulk update (issue #403).</summary>
    internal static string? ValidateUpdate(SupportCase updated)
        => updated.Category is not null && !CaseCategories.IsValid(updated.Category, updated.Subcategory)
            ? "Pick a category and subcategory from the list." : null;

    /// <summary>Issue #21: build the "raise in ServiceNow" request and keep it for review. Nothing is sent.</summary>
    [HttpPost("{id}/servicenow/raise")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> RaiseInServiceNow(string id, CancellationToken ct)
    {
        var res = await repo.RaiseCaseInServiceNowAsync(id, ct);
        return res.Preview is { } preview ? Ok(preview)
            : res.StatusCode == 404 ? NotFound() : StatusCode(res.StatusCode, new { error = res.Error });
    }

    /// <summary>Issue #703: the paused message while the daily AI spend limit is reached, else null.</summary>
    [HttpGet("summary/paused")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> SummaryPaused(CancellationToken ct)
        => Ok(new { message = await repo.IsAiPausedAsync(ct) ? AiSpend.PausedMessage : null });

    /// <summary>Issue #141: queue a new AI summary. Anyone who can see the case may ask; demo data is never summarised.</summary>
    [HttpPost("{id}/summary/refresh")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> RefreshSummary(string id, CancellationToken ct)
    {
        if (HttpContext.RequestServices.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true })
            return Conflict(new { error = "AI summaries only run on live data." });
        var res = await repo.RequestCaseSummaryAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.StatusCode switch
        {
            // A body, because the site reads every reply as JSON.
            202 => Accepted(new { queued = true }),
            404 => NotFound(),
            _ => StatusCode(res.StatusCode, new { error = res.Error }),
        };
    }

    /// <summary>Issue #484: link a vendor case and a customer case by hand. Only Sync stores it: nothing goes to ServiceNow or Flexera.</summary>
    [HttpPost("{id}/links/{otherId}")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public Task<IActionResult> Link(string id, string otherId, CancellationToken ct) => SetLink(id, otherId, true, ct);

    [HttpDelete("{id}/links/{otherId}")]
    [Authorize(Policy = AuthorizationPolicies.CaseLinksDelete)]
    public Task<IActionResult> Unlink(string id, string otherId, CancellationToken ct) => SetLink(id, otherId, false, ct);

    private async Task<IActionResult> SetLink(string id, string otherId, bool linked, CancellationToken ct)
    {
        var res = await repo.SetVendorCaseLinkAsync(id, otherId, linked, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct);
        return res.StatusCode switch
        {
            200 => Ok(new { linked }),
            404 => NotFound(),
            _ => StatusCode(res.StatusCode, new { error = res.Error }),
        };
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.CasesDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
        => await repo.DeleteCaseAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct) ? NoContent() : NotFound();
}

/// <summary>Issue #174: case analytics for the Reports page. Anyone who can read cases can read the figures.</summary>
[ApiController]
[Route("api/reports")]
[Authorize]
public sealed class ReportsController(ISamSyncRepository repo) : ControllerBase
{
    private const int MaxRangeDays = 366 * 5;

    /// <summary>Issue #150. Empty without a database: what was sent and acknowledged lives in the audit log.</summary>
    [HttpGet("escalations")]
    [Authorize(Policy = AuthorizationPolicies.EscalationsRead)]
    public async Task<IActionResult> EscalationList([FromServices] IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return Ok(new { thresholds = new EscalationThresholds(), items = Array.Empty<EscalationItem>() });
        var thresholds = await EscalationThresholdsAsync(services, ct);
        return Ok(new { thresholds, items = await Escalations.ReadAsync(db, thresholds, DateTimeOffset.UtcNow, ct, await SlaPoliciesAsync(services, ct)) });
    }

    /// <summary>Issue #655: cases past, or three quarters of the way to, their response limit, for Home's "My work". Only ids and hours: the cases themselves come from GET /cases.</summary>
    [HttpGet("sla-watch")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> SlaWatch([FromServices] IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return Ok(Array.Empty<object>());
        var thresholds = await EscalationThresholdsAsync(services, ct);
        var items = await Escalations.ReadAsync(db, thresholds, DateTimeOffset.UtcNow, ct, await SlaPoliciesAsync(services, ct), 0.75);
        return Ok(items.Select(i => new { i.Id, i.HoursQuiet, i.LimitHours }));
    }

    public sealed record AcknowledgeEscalationRequest(string? Note);

    /// <summary>Issue #150: a Lead acknowledges an escalated case, with a note. Audited; the Leads hear again only after another full limit with no response.</summary>
    [HttpPost("escalations/{caseId:guid}/acknowledge")]
    [Authorize(Policy = AuthorizationPolicies.EscalationsRead)]
    public async Task<IActionResult> AcknowledgeEscalation(Guid caseId, [FromBody] AcknowledgeEscalationRequest req, [FromServices] IServiceProvider services, CancellationToken ct)
    {
        var note = req.Note?.Trim();
        if (string.IsNullOrEmpty(note) || note.Length > 1000) return BadRequest(new { error = "Add a note of up to 1000 characters." });
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return NotFound();
        var now = DateTimeOffset.UtcNow;
        var item = (await Escalations.ReadAsync(db, await EscalationThresholdsAsync(services, ct), now, ct, await SlaPoliciesAsync(services, ct))).FirstOrDefault(i => i.Id == caseId);
        if (item is null) return NotFound(new { error = "This case is no longer escalated." });
        if (item.IsAcknowledged) return Conflict(new { error = $"Already acknowledged by {item.AcknowledgedBy}." });
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            SourceApp = "samsync",
            Action = Escalations.Acknowledged,
            EntitySchema = "shared",
            EntityTable = "cases",
            EntityId = caseId,
            DiffJson = JsonSerializer.Serialize(new { note, by = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.Email) ?? "A Lead", item.LastResponse, item.EscalatedAt }),
            OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { acknowledgedAt = now });
    }

    // The limits are settings, so demo mode reads live's (#319)
    private static async Task<EscalationThresholds> EscalationThresholdsAsync(IServiceProvider services, CancellationToken ct)
        => EscalationThresholds.Parse(await services.GetReferenceSamSyncDb()!.AutomationRules.AsNoTracking()
            .Where(r => r.JobKey == Escalations.JobKey).Select(r => r.ConditionsJson).FirstOrDefaultAsync(ct));

    // Settings too (#547): live's, whatever the data mode
    private static Task<IReadOnlyList<SlaPolicy>> SlaPoliciesAsync(IServiceProvider services, CancellationToken ct)
        => AccountsController.SlaPoliciesAsync(services, ct);

    [HttpGet("case-analytics")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> CaseAnalytics(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? accountId,
        [FromQuery] string? owner, [FromQuery] string? source, [FromQuery] string? category,
        [FromServices] IServiceProvider services, CancellationToken ct)
    {
        var today = LondonClock.Today();
        // Default: the last 12 calendar months, this one included
        var end = today;
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        if (!string.IsNullOrWhiteSpace(to) && !DateOnly.TryParseExact(to, "yyyy-MM-dd", out end))
            return BadRequest(new { error = "Give 'to' as yyyy-MM-dd." });
        if (!string.IsNullOrWhiteSpace(from) && !DateOnly.TryParseExact(from, "yyyy-MM-dd", out start))
            return BadRequest(new { error = "Give 'from' as yyyy-MM-dd." });
        if (start > end) return BadRequest(new { error = "'from' must be on or before 'to'." });
        if (end.DayNumber - start.DayNumber > MaxRangeDays) return BadRequest(new { error = "Pick a range of five years or less." });

        var cases = await repo.GetCasesAsync(ct: ct);
        var spikes = HealthScoreSettings.Parse(await repo.GetAppSettingAsync(HealthScoreSettings.Key, ct));
        return Ok(Data.CaseAnalytics.Compute(cases, new Data.CaseAnalytics.Filters(start, end, accountId, owner, source, category), today,
            spikes, await CaseProductsAsync(services.GetService<SamSyncDbContext>(), ct)));
    }

    // Case id to the product of the problem it's linked to (the first by name, when there are several). Empty without a database
    [NonAction]
    public static async Task<IReadOnlyDictionary<string, string>> CaseProductsAsync(SamSyncDbContext? db, CancellationToken ct)
    {
        if (db is null) return new Dictionary<string, string>();
        var rows = await (from link in db.ProblemCases.AsNoTracking()
                          join problem in db.Problems.AsNoTracking() on link.ProblemId equals problem.Id
                          where problem.ArchivedAt == null && problem.Product != null && problem.Product != ""
                          select new { link.CaseId, problem.Product }).ToListAsync(ct);
        return rows.GroupBy(r => r.CaseId).ToDictionary(g => g.Key.ToString(), g => g.Select(r => r.Product!.Trim()).Order(StringComparer.OrdinalIgnoreCase).First());
    }
}

[ApiController]
[Route("api/mappings")]
[Authorize]
public sealed class MappingsController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.MappingsRead)]
    public async Task<ActionResult<IEnumerable<ServiceNowAccountMapping>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("mappings", () => repo.GetMappingsAsync(ct), ct));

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
[Route("api/users")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class UsersController(ISamSyncRepository repo) : ControllerBase
{
    [HttpGet]
    [Revalidate]
    public async Task<ActionResult<IEnumerable<AppUser>>> GetAll([FromServices] CachedLists lists, CancellationToken ct)
        => Ok(await lists.GetAsync("users", () => repo.GetUsersAsync(ct), ct));
}

[ApiController]
[Route("api/data-versions")]
[Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
public sealed class DataVersionsController(ISamSyncRepository repo) : ControllerBase
{
    /// <summary>Issue #181: a change counter per list, so the app's background refresh fetches only lists that changed.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => Ok(new { lists = await repo.GetDataVersionsAsync(ct) });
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
}

[ApiController]
[Route("api/notes")]
[Authorize]
public sealed class NotesController(ISamSyncRepository repo) : ControllerBase
{
    // Issue #181: the app asks per record, several at once: ?entityType=Renewal&entityId=a&entityId=b
    public const int MaxRecordsPerRequest = 200;

    [HttpGet]
    [Revalidate]
    [Authorize(Policy = AuthorizationPolicies.NotesRead)]
    public async Task<ActionResult<IEnumerable<TimelineNote>>> GetAll([FromQuery] string? entityType, [FromQuery] string[]? entityId, CancellationToken ct)
    {
        // Every note with its inline attachments is too much for one reply
        if (string.IsNullOrWhiteSpace(entityType)) return BadRequest(new { error = "Say which kind of record to read notes for (entityType)." });
        var ids = entityId is { Length: > 0 } ? entityId : null;
        if (ids?.Length > MaxRecordsPerRequest) return BadRequest(new { error = $"Ask for at most {MaxRecordsPerRequest} records at a time." });
        return Ok(await repo.GetNotesAsync(entityType, ids, ct));
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.NotesWrite)]
    public async Task<ActionResult<TimelineNote>> Create([FromBody] TimelineNote note, CancellationToken ct)
    {
        // The author is whoever is signed in, never what the body says.
        note.AuthorName = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        note.AuthorRole = User.FindFirstValue(ClaimTypes.Role) ?? Roles.ReadOnly;
        note.Attachments ??= [];
        if (NoteAttachmentRules.Check(note.Attachments) is { } error) return BadRequest(new { error });
        return Ok(await repo.CreateNoteAsync(note, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, ct));
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.NotesDelete)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var canDeleteAny = User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Lead);
        return await repo.DeleteNoteAsync(id, User.FindFirstValue(ClaimTypes.Email) ?? string.Empty, canDeleteAny, ct) switch
        {
            NoteDeleteResult.Deleted => NoContent(),
            NoteDeleteResult.NotAllowed => Forbid(),
            _ => NotFound()
        };
    }
}
