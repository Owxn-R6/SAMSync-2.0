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
/// Issue #551: the playbooks on an account's plan tab. Lists the playbooks Admins keep (read from the live database in both
/// data modes, like the #547 templates) and the account's open runs with their progress; starts one; ticks off its tasks.
/// Account rights. Every change is in the audit log.
/// </summary>
[ApiController]
[Route("api/playbooks")]
[Authorize]
public sealed class PlaybooksController(IServiceProvider services) : ControllerBase
{
    public sealed record StartInput(Guid PlaybookId);

    public sealed record TaskInput(bool Done);

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private ConflictObjectResult NoDatabase() => Conflict(new { error = "Playbooks need the database." });

    [HttpGet("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return NotFound();
        if (await AccountAsync(db, accountId, ct) is null) return NotFound();
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPost("{accountId:guid}/start")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Start(Guid accountId, [FromBody] StartInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (await AccountAsync(db, accountId, ct) is not { } account) return NotFound();
        var playbook = (await ReadPlaybooksAsync(ct)).FirstOrDefault(p => p.Id == input.PlaybookId);
        if (playbook is null) return BadRequest(new { error = "That playbook wasn't found. An Admin may have removed it." });
        if (account.RetiredAt is not null) return BadRequest(new { error = "Playbooks can't start on a retired customer." });
        var (summary, started) = await Playbooks.StartAsync(db, account, playbook, await ActorIdAsync(db, ct), null, "samsync", dryRun: false, ct);
        return started ? Ok(await DetailAsync(db, accountId, ct)) : Conflict(new { error = summary });
    }

    /// <summary>Ticks a playbook task done or not done. The run closes when its last task is done.</summary>
    [HttpPut("{accountId:guid}/tasks/{taskId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> SetTask(Guid accountId, Guid taskId, [FromBody] TaskInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var found = await (from t in db.ConsultancyTasks
                           join r in db.AccountPlaybooks on t.PlaybookRunId equals r.Id
                           where t.Id == taskId && t.ArchivedAt == null && r.AccountId == accountId
                           select new { Task = t, Run = r }).FirstOrDefaultAsync(ct);
        if (found is null) return NotFound();
        var (task, run) = (found.Task, found.Run);
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var before = task.StatusCode;
        task.StatusCode = input.Done ? Playbooks.Done : before == Playbooks.Done ? "New" : before;
        if (task.StatusCode == before) return Ok(await DetailAsync(db, accountId, ct));
        task.UpdatedAt = now;
        task.UpdatedByUserId = actorId;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "samsync", Action = "TaskUpdated", EntitySchema = "samsync",
            EntityTable = "consultancy_tasks", EntityId = task.Id, OccurredAt = now,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data = new { from = before, to = task.StatusCode, playbookRunId = run.Id } }),
        });
        await db.SaveChangesAsync(ct);
        // Closed only by ticking here; one finished by other means is closed when it is next started
        if (run.ClosedAt is null && input.Done && await Playbooks.IsFinishedAsync(db, run.Id, ct))
        {
            run.ClosedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return Ok(await DetailAsync(db, accountId, ct));
    }

    private async Task<IReadOnlyList<Playbook>> ReadPlaybooksAsync(CancellationToken ct)
        => services.GetReferenceSamSyncDb() is { } reference ? await Playbook.ReadAsync(reference, ct) : [];

    private static Task<SharedAccount?> AccountAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
        => db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);

    private async Task<Guid?> ActorIdAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<object> DetailAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // Open runs, and the five latest closed ones so a finished playbook doesn't vanish the moment it's done
        var runs = await db.AccountPlaybooks.AsNoTracking().Where(r => r.AccountId == accountId && r.ClosedAt == null).ToListAsync(ct);
        runs.AddRange(await db.AccountPlaybooks.AsNoTracking().Where(r => r.AccountId == accountId && r.ClosedAt != null)
            .OrderByDescending(r => r.ClosedAt).Take(5).ToListAsync(ct));
        var runIds = runs.Select(r => r.Id).ToList();
        var tasks = await db.ConsultancyTasks.AsNoTracking().Where(t => t.PlaybookRunId != null && runIds.Contains(t.PlaybookRunId.Value) && t.ArchivedAt == null)
            .OrderBy(t => t.BookedAt).ThenBy(t => t.TaskName).ToListAsync(ct);
        var userIds = tasks.Select(t => t.AssignedUserId).Concat(runs.Select(r => r.StartedByUserId)).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var ruleIds = runs.Select(r => r.StartedByRuleId).OfType<Guid>().Distinct().ToList();
        var rules = await db.AutomationRules.AsNoTracking().Where(r => ruleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        return new
        {
            accountId,
            playbooks = (await ReadPlaybooksAsync(ct)).Select(p => new { id = p.Id, name = p.Name, taskCount = p.Tasks.Count }),
            runs = runs.OrderBy(r => r.ClosedAt != null).ThenByDescending(r => r.StartedAt).Select(r =>
            {
                var mine = tasks.Where(t => t.PlaybookRunId == r.Id).ToList();
                return new
                {
                    id = r.Id,
                    playbookId = r.PlaybookId,
                    name = r.PlaybookName,
                    startedAt = r.StartedAt,
                    startedBy = r.StartedByRuleId is Guid rule ? rules.TryGetValue(rule, out var ruleName) ? $"the rule \"{ruleName}\"" : "an automation rule" : r.StartedByUserId is Guid s ? names.GetValueOrDefault(s) : null,
                    closedAt = r.ClosedAt,
                    done = mine.Count(t => t.StatusCode == Playbooks.Done),
                    total = mine.Count,
                    tasks = mine.Select(t =>
                    {
                        var due = t.BookedAt is { } b ? DateOnly.FromDateTime(b.UtcDateTime) : (DateOnly?)null;
                        var done = t.StatusCode == Playbooks.Done;
                        return new
                        {
                            id = t.Id,
                            name = t.TaskName,
                            status = t.StatusCode,
                            done,
                            dueDate = due,
                            overdue = !done && due < today,
                            assignedTo = t.AssignedUserId is Guid a ? names.GetValueOrDefault(a) : null,
                        };
                    }),
                };
            }),
        };
    }
}
