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
/// Issue #550: each account's savings ledger (potential against realised, hard saving or cost avoidance) and the portfolio
/// totals for Reporting. The pounds are finance data, so the whole ledger is for finance roles (FinanceAccess) on top of the
/// account rights: CJT can add and change but not delete. Every change is in the audit log.
/// </summary>
[ApiController]
[Route("api/account-savings")]
[Authorize]
public sealed class AccountSavingsController(IServiceProvider services) : ControllerBase
{
    public sealed record SavingInput(string? Title, string? Publisher, string? Product, string? Kind, string? Status,
        decimal? PotentialValue, decimal? RealisedValue, DateOnly? RealisedOn, Guid? OwnerUserId, string? SourceNote);

    public sealed record Totals(decimal Potential, decimal Realised, decimal RealisedThisYear, decimal HardSavingRealised, decimal CostAvoidanceRealised, int Count);

    private const int MaxNote = 4000;
    private const decimal MaxValue = 9_999_999_999.99m;   // numeric(12,2)
    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private static DateOnly Today => LondonClock.Today();
    private ConflictObjectResult NoDatabase() => Conflict(new { error = "The savings ledger needs the database." });

    /// <summary>
    /// Dropped savings count for nothing; potential is what's left to aim for and realised what's been banked.
    /// KEEP IN STEP with the view samsync.account_savings_totals (db/133), which ORBIT reads.
    /// </summary>
    public static Totals TotalsOf(IReadOnlyCollection<SamAccountSaving> items, DateOnly today)
    {
        var live = items.Where(i => i.ArchivedAt == null && i.Status != "Dropped").ToList();
        var yearStart = new DateOnly(today.Year, 1, 1);
        return new Totals(
            live.Sum(i => i.PotentialValue ?? 0),
            live.Sum(i => i.RealisedValue ?? 0),
            live.Where(i => i.RealisedOn >= yearStart).Sum(i => i.RealisedValue ?? 0),
            live.Where(i => i.Kind == "HardSaving").Sum(i => i.RealisedValue ?? 0),
            live.Where(i => i.Kind == "CostAvoidance").Sum(i => i.RealisedValue ?? 0),
            live.Count);
    }

    /// <summary>Every customer's totals together, and each customer with savings, most realised first (Reporting).</summary>
    [HttpGet("summary")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        if (!FinanceAccess.Allowed(User)) return Forbid();
        if (Db is not { } db) return Ok(new { totals = TotalsOf([], Today), accounts = Array.Empty<object>() });
        var items = await db.AccountSavings.AsNoTracking()
            .Where(s => s.ArchivedAt == null && db.Accounts.Any(a => a.Id == s.AccountId && a.ArchivedAt == null)).ToListAsync(ct);
        var ids = items.Select(i => i.AccountId).Distinct().ToList();
        var names = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var today = Today;
        return Ok(new
        {
            totals = TotalsOf(items, today),
            accounts = items.GroupBy(i => i.AccountId)
                .Select(g => new { accountId = g.Key, accountName = names.GetValueOrDefault(g.Key) ?? "", totals = TotalsOf(g.ToList(), today) })
                .Where(a => a.totals.Count > 0)
                .OrderByDescending(a => a.totals.Realised).ThenByDescending(a => a.totals.Potential).ThenBy(a => a.accountName),
        });
    }

    [HttpGet("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        if (!FinanceAccess.Allowed(User)) return Forbid();
        if (Db is not { } db) return NotFound();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPost("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Create(Guid accountId, [FromBody] SavingInput input, CancellationToken ct)
    {
        if (!FinanceAccess.Allowed(User)) return Forbid();
        if (Db is not { } db) return NoDatabase();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        if (await ErrorAsync(db, input, null, ct) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var item = new SamAccountSaving { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
        Apply(item, input, actorId, now);
        db.AccountSavings.Add(item);
        Audit(db, actorId, "AccountSavingCreated", item.Id, new { accountId, after = Fields(item) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPut("{accountId:guid}/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Update(Guid accountId, Guid id, [FromBody] SavingInput input, CancellationToken ct)
    {
        if (!FinanceAccess.Allowed(User)) return Forbid();
        if (Db is not { } db) return NoDatabase();
        var item = await db.AccountSavings.FirstOrDefaultAsync(s => s.Id == id && s.AccountId == accountId && s.ArchivedAt == null, ct);
        if (item is null) return NotFound();
        if (await ErrorAsync(db, input, item, ct) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var before = Fields(item);
        Apply(item, input, actorId, now);
        Audit(db, actorId, "AccountSavingUpdated", item.Id, new { accountId, before, after = Fields(item) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpDelete("{accountId:guid}/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsDelete)]
    public async Task<IActionResult> Delete(Guid accountId, Guid id, CancellationToken ct)
    {
        if (!FinanceAccess.Allowed(User)) return Forbid();
        if (Db is not { } db) return NoDatabase();
        var item = await db.AccountSavings.FirstOrDefaultAsync(s => s.Id == id && s.AccountId == accountId && s.ArchivedAt == null, ct);
        if (item is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        item.ArchivedAt = item.UpdatedAt = now;
        item.UpdatedByUserId = actorId;
        Audit(db, actorId, "AccountSavingDeleted", item.Id, new { accountId, before = Fields(item) }, now);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static async Task<string?> ErrorAsync(SamSyncDbContext db, SavingInput input, SamAccountSaving? saved, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 200) return "Give it a title of 200 characters or fewer.";
        if (input.Publisher is { Length: > 200 } || input.Product is { Length: > 200 }) return "Publisher and product must be 200 characters or fewer.";
        if (input.Kind is null || !SamAccountSaving.Kinds.Contains(input.Kind)) return $"Kind must be one of: {string.Join(", ", SamAccountSaving.Kinds)}.";
        if (input.Status is null || !SamAccountSaving.Statuses.Contains(input.Status)) return $"Status must be one of: {string.Join(", ", SamAccountSaving.Statuses)}.";
        if (input.PotentialValue is < 0 or > MaxValue || input.RealisedValue is < 0 or > MaxValue) return "Values must be pounds of zero or more.";
        if ((input.RealisedValue is null) != (input.RealisedOn is null)) return "Give the realised value and the day it was realised together.";
        if (input.Status == "Realised" && input.RealisedValue is null) return "A realised saving needs its realised value and date.";
        if (input.SourceNote is { Length: > MaxNote }) return $"The source note must be {MaxNote} characters or fewer.";
        // Issue #486: someone who can be assigned work; the one already saved may stay even if they no longer can
        return input.OwnerUserId is Guid o && o != saved?.OwnerUserId
            && !(await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == o && u.IsActive && u.ArchivedAt == null && u.CanBeAssigned, ct) is { } person
                 && TeamWork.Allows(person.TeamName, TeamWork.AccountPlans))
            ? "The owner must be someone who can be assigned work."
            : null;
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static void Apply(SamAccountSaving item, SavingInput input, Guid? actorId, DateTimeOffset now)
    {
        item.Title = input.Title!.Trim();
        item.Publisher = Trimmed(input.Publisher);
        item.Product = Trimmed(input.Product);
        item.Kind = input.Kind!;
        item.Status = input.Status!;
        item.PotentialValue = input.PotentialValue;
        item.RealisedValue = input.RealisedValue;
        item.RealisedOn = input.RealisedOn;
        item.OwnerUserId = input.OwnerUserId;
        item.SourceNote = input.SourceNote?.Trim() ?? string.Empty;
        item.UpdatedAt = now;
        item.UpdatedByUserId = actorId;
    }

    private static object Fields(SamAccountSaving s) => new
    {
        s.Title, s.Publisher, s.Product, s.Kind, s.Status, s.PotentialValue, s.RealisedValue, s.RealisedOn, s.OwnerUserId, s.SourceNote,
    };

    private static Task<bool> AccountExistsAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
        => db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);

    private async Task<Guid?> ActorIdAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private void Audit(SamSyncDbContext db, Guid? actorId, string action, Guid entityId, object diff, DateTimeOffset now)
        => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "samsync",
            EntityTable = "account_savings",
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data = diff }, JsonSerializerOptions.Web),
            OccurredAt = now,
        });

    private static async Task<object> DetailAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
    {
        var items = await db.AccountSavings.AsNoTracking().Where(s => s.AccountId == accountId && s.ArchivedAt == null).ToListAsync(ct);
        var owners = items.Select(i => i.OwnerUserId).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => owners.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new
        {
            accountId,
            totals = TotalsOf(items, Today),
            items = items
                .OrderBy(i => Array.IndexOf(SamAccountSaving.Statuses, i.Status)).ThenByDescending(i => i.PotentialValue ?? 0).ThenBy(i => i.Title)
                .Select(i => new
                {
                    id = i.Id,
                    title = i.Title,
                    publisher = i.Publisher,
                    product = i.Product,
                    kind = i.Kind,
                    status = i.Status,
                    potentialValue = i.PotentialValue,
                    realisedValue = i.RealisedValue,
                    realisedOn = i.RealisedOn,
                    ownerUserId = i.OwnerUserId,
                    ownerName = i.OwnerUserId is Guid o ? names.GetValueOrDefault(o) : null,
                    sourceNote = i.SourceNote,
                }),
        };
    }
}
