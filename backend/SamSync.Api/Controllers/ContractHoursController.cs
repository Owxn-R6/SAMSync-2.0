using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #552: an account's contracted hours and the time spent against them, on the account's Consultancy tab. Anyone who can
/// read the account sees the balance; the roles that edit consultancy tasks enter their own time; Admin and Lead set the contract
/// and change anyone's entries. Time is entered by a person, so an API client can't add any. Every change is in the audit log.
/// </summary>
[ApiController]
[Route("api/contract-hours")]
[Authorize]
public sealed class ContractHoursController(IServiceProvider services) : ControllerBase
{
    public sealed record ContractInput(decimal HoursPerPeriod, int PeriodMonths, DateOnly PeriodStart);

    public sealed record EntryInput(DateOnly Date, decimal Hours, string? Note, Guid? ProjectId, Guid? TaskId, Guid? UserId);

    private PlatformDbContext? Db => services.GetService<PlatformDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private bool IsPerson => !User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient);
    private bool IsManager => IsPerson && (User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Lead));
    private ConflictObjectResult NoDatabase() => Conflict(new { error = "Contract hours need the database." });
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    [HttpGet("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return NotFound();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        return Ok(await DetailAsync(db, accountId, await ActorIdAsync(db, ct), ct));
    }

    [HttpPut("{accountId:guid}/contract")]
    [Authorize(Policy = AuthorizationPolicies.ContractHoursManage)]
    public async Task<IActionResult> SetContract(Guid accountId, [FromBody] ContractInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        if (input.HoursPerPeriod is <= 0 or > 100000) return BadRequest(new { error = "Hours per period must be more than 0 and at most 100,000." });
        if (!ContractHours.PeriodLengths.Contains(input.PeriodMonths)) return BadRequest(new { error = "The period must be 1, 3, 6 or 12 months." });
        var actorId = await ActorIdAsync(db, ct);
        var row = await db.ContractHours.FirstOrDefaultAsync(c => c.AccountId == accountId, ct);
        var before = row is null ? null : new { row.HoursPerPeriod, row.PeriodMonths, row.PeriodStart };
        if (row is null) db.ContractHours.Add(row = new SamContractHours { AccountId = accountId });
        row.HoursPerPeriod = Math.Round(input.HoursPerPeriod, 2);
        row.PeriodMonths = input.PeriodMonths;
        row.PeriodStart = input.PeriodStart;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = actorId;
        Audit(db, actorId, "ContractHoursSet", "contract_hours", accountId, new { from = before, to = new { row.HoursPerPeriod, row.PeriodMonths, row.PeriodStart } });
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, actorId, ct));
    }

    /// <summary>The contract has ended: the balance goes; the time entries stay.</summary>
    [HttpDelete("{accountId:guid}/contract")]
    [Authorize(Policy = AuthorizationPolicies.ContractHoursManage)]
    public async Task<IActionResult> RemoveContract(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (await db.ContractHours.FirstOrDefaultAsync(c => c.AccountId == accountId, ct) is not { } row) return NotFound();
        var actorId = await ActorIdAsync(db, ct);
        db.ContractHours.Remove(row);
        Audit(db, actorId, "ContractHoursRemoved", "contract_hours", accountId, new { from = new { row.HoursPerPeriod, row.PeriodMonths, row.PeriodStart } });
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, actorId, ct));
    }

    [HttpPost("{accountId:guid}/entries")]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<IActionResult> AddEntry(Guid accountId, [FromBody] EntryInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        if (await ActorIdAsync(db, ct) is not Guid actorId) return Forbidden("Time is entered by a person signed in to Sync.");
        var entry = new SamTimeEntry { Id = Guid.NewGuid(), AccountId = accountId };
        if (await ApplyAsync(db, entry, input, actorId, ct) is { } error) return error;
        db.TimeEntries.Add(entry);
        Audit(db, actorId, "TimeEntryAdded", "time_entries", entry.Id, new { accountId, to = Snapshot(entry) });
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, actorId, ct));
    }

    [HttpPut("{accountId:guid}/entries/{entryId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.TasksWrite)]
    public async Task<IActionResult> UpdateEntry(Guid accountId, Guid entryId, [FromBody] EntryInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (await ActorIdAsync(db, ct) is not Guid actorId) return Forbidden("Time is entered by a person signed in to Sync.");
        if (await db.TimeEntries.FirstOrDefaultAsync(t => t.Id == entryId && t.AccountId == accountId && t.ArchivedAt == null, ct) is not { } entry) return NotFound();
        if (entry.UserId != actorId && !IsManager) return Forbidden("Only an Admin or a Lead can change someone else's time.");
        var before = Snapshot(entry);
        if (await ApplyAsync(db, entry, input with { UserId = input.UserId ?? entry.UserId }, actorId, ct) is { } error) return error;
        Audit(db, actorId, "TimeEntryUpdated", "time_entries", entry.Id, new { accountId, from = before, to = Snapshot(entry) });
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, actorId, ct));
    }

    [HttpDelete("{accountId:guid}/entries/{entryId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.TimeEntriesDelete)]
    public async Task<IActionResult> RemoveEntry(Guid accountId, Guid entryId, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (await ActorIdAsync(db, ct) is not Guid actorId) return Forbidden("Time is entered by a person signed in to Sync.");
        if (await db.TimeEntries.FirstOrDefaultAsync(t => t.Id == entryId && t.AccountId == accountId && t.ArchivedAt == null, ct) is not { } entry) return NotFound();
        if (entry.UserId != actorId && !IsManager) return Forbidden("Only an Admin or a Lead can remove someone else's time.");
        entry.ArchivedAt = entry.UpdatedAt = DateTimeOffset.UtcNow;
        entry.UpdatedByUserId = actorId;
        Audit(db, actorId, "TimeEntryRemoved", "time_entries", entry.Id, new { accountId, from = Snapshot(entry) });
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, actorId, ct));
    }

    /// <summary>Checks the input and copies it onto the entry. A task's project is the entry's project; both must be the account's.</summary>
    private async Task<IActionResult?> ApplyAsync(PlatformDbContext db, SamTimeEntry entry, EntryInput input, Guid actorId, CancellationToken ct)
    {
        var userId = input.UserId ?? actorId;
        if (userId != actorId && !IsManager) return Forbidden("Only an Admin or a Lead can enter time for someone else.");
        if (userId != actorId && !await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.ArchivedAt == null, ct))
            return BadRequest(new { error = "That person wasn't found." });
        if (input.Hours is <= 0 or > 24) return BadRequest(new { error = "Hours must be more than 0 and at most 24." });
        // A day ahead of UTC so a UK evening after midnight UTC isn't refused
        if (input.Date > Today.AddDays(1)) return BadRequest(new { error = "Time can't be entered for a future day." });
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note?.Length > 1000) return BadRequest(new { error = "Keep the note to 1,000 characters." });

        var projectId = input.ProjectId;
        if (input.TaskId is Guid taskId)
        {
            var task = await (from t in db.ConsultancyTasks
                              where t.Id == taskId && t.ArchivedAt == null
                              let projectAccount = db.ConsultancyProjects.Where(p => p.Id == t.ProjectId).Select(p => (Guid?)p.AccountId).FirstOrDefault()
                              let runAccount = db.AccountPlaybooks.Where(r => r.Id == t.PlaybookRunId).Select(r => (Guid?)r.AccountId).FirstOrDefault()
                              select new { t.ProjectId, Account = projectAccount ?? runAccount }).FirstOrDefaultAsync(ct);
            if (task is null || task.Account != entry.AccountId) return BadRequest(new { error = "That task isn't one of this customer's." });
            if (projectId is not null && task.ProjectId is not null && projectId != task.ProjectId) return BadRequest(new { error = "That task belongs to another project." });
            projectId = task.ProjectId ?? projectId;
        }
        if (projectId is Guid pid && !await db.ConsultancyProjects.AnyAsync(p => p.Id == pid && p.AccountId == entry.AccountId && p.ArchivedAt == null, ct))
            return BadRequest(new { error = "That project isn't one of this customer's." });

        entry.UserId = userId;
        entry.EntryDate = input.Date;
        entry.Hours = Math.Round(input.Hours, 2);
        entry.Note = note;
        entry.ProjectId = projectId;
        entry.TaskId = input.TaskId;
        entry.UpdatedAt = DateTimeOffset.UtcNow;
        entry.UpdatedByUserId = actorId;
        return null;
    }

    private ObjectResult Forbidden(string error) => StatusCode(StatusCodes.Status403Forbidden, new { error });

    private static object Snapshot(SamTimeEntry e) => new { e.UserId, date = e.EntryDate, e.Hours, e.Note, e.ProjectId, e.TaskId };

    private void Audit(PlatformDbContext db, Guid? actorId, string action, string table, Guid entityId, object data) => db.AuditLogs.Add(new SharedAuditLog
    {
        Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "samsync", Action = action, EntitySchema = "samsync",
        EntityTable = table, EntityId = entityId, OccurredAt = DateTimeOffset.UtcNow,
        DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data }),
    });

    private static Task<bool> AccountExistsAsync(PlatformDbContext db, Guid accountId, CancellationToken ct)
        => db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);

    private async Task<Guid?> ActorIdAsync(PlatformDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return !IsPerson || email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<object> DetailAsync(PlatformDbContext db, Guid accountId, Guid? actorId, CancellationToken ct)
    {
        var today = Today;
        var contract = await db.ContractHours.AsNoTracking().FirstOrDefaultAsync(c => c.AccountId == accountId, ct);
        var balance = contract is null ? null : await ContractHours.BalanceAsync(db, contract, today, ct);
        // The contract's current period, else the last 90 days
        var (from, to) = balance is null ? (today.AddDays(-90), today.AddDays(2)) : (balance.PeriodStart, balance.PeriodEnd);
        var entries = await db.TimeEntries.AsNoTracking()
            .Where(t => t.AccountId == accountId && t.ArchivedAt == null && t.EntryDate >= from && t.EntryDate < to)
            .OrderByDescending(t => t.EntryDate).ThenByDescending(t => t.CreatedAt).ToListAsync(ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => p.AccountId == accountId && p.ArchivedAt == null)
            .OrderBy(p => p.ProjectName).Select(p => new { p.Id, p.ProjectName, p.EstimatedHours }).ToListAsync(ct);
        var projectIds = projects.Select(p => p.Id).ToList();
        var logged = await db.TimeEntries.AsNoTracking().Where(t => t.ProjectId != null && projectIds.Contains(t.ProjectId.Value) && t.ArchivedAt == null)
            .GroupBy(t => t.ProjectId!.Value).Select(g => new { g.Key, Hours = g.Sum(t => t.Hours) }).ToDictionaryAsync(g => g.Key, g => g.Hours, ct);
        var runIds = db.AccountPlaybooks.Where(r => r.AccountId == accountId).Select(r => r.Id);
        var tasks = await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && ((t.ProjectId != null && projectIds.Contains(t.ProjectId.Value)) || (t.PlaybookRunId != null && runIds.Contains(t.PlaybookRunId.Value))))
            .OrderBy(t => t.TaskName).Select(t => new { t.Id, t.TaskName, t.ProjectId, t.EstimatedHours }).ToListAsync(ct);
        var userIds = entries.Select(e => e.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var projectNames = projects.ToDictionary(p => p.Id, p => p.ProjectName);
        var taskNames = tasks.ToDictionary(t => t.Id, t => t.TaskName);

        // Burn-down: what was left at the start of the period and after each day with time on it, to today
        var burndown = new List<object>();
        if (balance is not null)
        {
            var left = balance.Hours;
            burndown.Add(new { date = balance.PeriodStart, remaining = left });
            foreach (var day in entries.Where(e => e.EntryDate <= today).GroupBy(e => e.EntryDate).OrderBy(g => g.Key))
                burndown.Add(new { date = day.Key, remaining = left -= day.Sum(e => e.Hours) });
            if (today >= balance.PeriodStart && today < balance.PeriodEnd) burndown.Add(new { date = today, remaining = left });
        }

        return new
        {
            accountId,
            canEnter = actorId is not null && new[] { Roles.Admin, Roles.Lead, Roles.Consultant, Roles.Cjt }.Any(User.IsInRole),
            canManage = IsManager,
            contract = contract is null ? null : new { contract.HoursPerPeriod, contract.PeriodMonths, contract.PeriodStart },
            balance = balance is null ? null : new
            {
                balance.PeriodStart, balance.PeriodEnd, balance.Hours, balance.Used, balance.Remaining, balance.RemainingPercent,
            },
            burndown,
            entries = entries.Select(e => new
            {
                id = e.Id,
                date = e.EntryDate,
                hours = e.Hours,
                note = e.Note,
                userId = e.UserId,
                userName = names.GetValueOrDefault(e.UserId),
                projectId = e.ProjectId,
                projectName = e.ProjectId is Guid p ? projectNames.GetValueOrDefault(p) : null,
                taskId = e.TaskId,
                taskName = e.TaskId is Guid t ? taskNames.GetValueOrDefault(t) : null,
                canEdit = actorId is not null && (e.UserId == actorId || IsManager),
            }),
            // The consultancy hours already kept: each project's estimate beside the time logged on it
            projects = projects.Select(p => new { id = p.Id, name = p.ProjectName, estimatedHours = p.EstimatedHours, loggedHours = logged.GetValueOrDefault(p.Id) }),
            tasks = tasks.Select(t => new { id = t.Id, name = t.TaskName, projectId = t.ProjectId, estimatedHours = t.EstimatedHours }),
        };
    }
}
