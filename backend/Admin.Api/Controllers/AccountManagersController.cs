using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #489: the account manager names in use (db/099 keeps the list), and merging two spellings of one person, which
/// changes every customer that has the old one. Account managers aren't users (owner decision, 24 Dec). Admins only; audited.
/// </summary>
[ApiController]
[Route("api/account-managers")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class AccountManagersController(IServiceProvider services) : ControllerBase
{
    public sealed record AccountManagerRow(string Name, int Customers);
    public sealed record MergeRequest(string? From, string? To);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Ok(new { available = false, managers = Array.Empty<AccountManagerRow>() });
        var managers = await db.Database.SqlQuery<AccountManagerRow>($"""
            SELECT m.name AS "Name", (SELECT count(*)::int FROM shared.accounts a WHERE lower(a.account_manager) = m.name_key AND a.archived_at IS NULL) AS "Customers"
              FROM shared.account_managers m ORDER BY m.name_key
            """).ToListAsync(ct);
        return Ok(new { available = true, managers });
    }

    [HttpPost("merge")]
    public async Task<IActionResult> Merge([FromBody] MergeRequest body, CancellationToken ct)
    {
        var from = body.From?.Trim() ?? "";
        var to = body.To?.Trim() ?? "";
        if (from.Length == 0 || to.Length == 0) return BadRequest(new { error = "Choose the name to merge and the name to keep." });
        if (to.Length > 200 || to.Any(char.IsControl)) return BadRequest(new { error = "The name to keep must be 200 characters or fewer, without control characters." });
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Conflict(new { error = "Merging account managers needs the PostgreSQL database." });

        var actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        // The merge and its audit row commit together; the retrying strategy needs the transaction inside it
        var changed = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var count = await db.Database.SqlQuery<int>($"SELECT shared.merge_account_managers({from}, {to}, {actorId}) AS \"Value\"").SingleAsync(ct);
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = actorId,
                SourceApp = "admin",
                Action = "AccountManagersMerged",
                EntitySchema = "shared",
                EntityTable = "account_managers",
                DiffJson = JsonSerializer.Serialize(new { from, to, customers = count }),
                OccurredAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return count;
        });
        return Ok(new { customers = changed });
    }
}
