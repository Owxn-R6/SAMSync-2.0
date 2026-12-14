using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/audit")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class AuditController(IServiceProvider services) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? sourceApp,
        [FromQuery] string? action,
        [FromQuery] string? entityTable,
        [FromQuery] string? search,
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken ct = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 200);
        var safeOffset = Math.Max(0, offset);

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var users = store.Users.ToDictionary(u => u.Id, u => u);
                var query = store.AuditLogs.AsEnumerable();

                if (!string.IsNullOrWhiteSpace(sourceApp))
                {
                    query = query.Where(a => string.Equals(a.SourceApp, sourceApp.Trim(), StringComparison.OrdinalIgnoreCase));
                }
                if (!string.IsNullOrWhiteSpace(action))
                {
                    query = query.Where(a => a.Action.Contains(action.Trim(), StringComparison.OrdinalIgnoreCase));
                }
                if (!string.IsNullOrWhiteSpace(entityTable))
                {
                    query = query.Where(a => string.Equals(a.EntityTable, entityTable.Trim(), StringComparison.OrdinalIgnoreCase));
                }
                if (!string.IsNullOrWhiteSpace(search))
                {
                    var term = search.Trim();
                    query = query.Where(a =>
                        a.Action.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        a.EntityTable.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        (a.DiffJson?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
                }

                var ordered = query.OrderByDescending(a => a.OccurredAt).ToList();
                var page = ordered.Skip(safeOffset).Take(safeLimit).Select(a =>
                {
                    users.TryGetValue(a.ActorUserId ?? Guid.Empty, out var actor);
                    return new
                    {
                        id = a.Id,
                        actorUserId = a.ActorUserId,
                        actorName = actor?.FullName ?? "System",
                        actorEmail = actor?.Email ?? string.Empty,
                        sourceApp = a.SourceApp,
                        action = a.Action,
                        entitySchema = a.EntitySchema,
                        entityTable = a.EntityTable,
                        entityId = a.EntityId,
                        diffJson = a.DiffJson,
                        occurredAt = a.OccurredAt.ToString("O"),
                    };
                }).ToList();

                return Ok(new { total = ordered.Count, items = page });
            }
        }

        var dbQuery = db.AuditLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(sourceApp))
        {
            var app = sourceApp.Trim().ToLowerInvariant();
            dbQuery = dbQuery.Where(a => a.SourceApp == app);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var act = action.Trim();
            dbQuery = dbQuery.Where(a => EF.Functions.ILike(a.Action, $"%{act}%"));
        }

        if (!string.IsNullOrWhiteSpace(entityTable))
        {
            var tbl = entityTable.Trim().ToLowerInvariant();
            dbQuery = dbQuery.Where(a => a.EntityTable == tbl);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            dbQuery = dbQuery.Where(a =>
                EF.Functions.ILike(a.Action, $"%{term}%") ||
                EF.Functions.ILike(a.EntityTable, $"%{term}%") ||
                (a.DiffJson != null && EF.Functions.ILike(a.DiffJson, $"%{term}%")));
        }

        var total = await dbQuery.CountAsync(ct);
        var logs = await dbQuery
            .OrderByDescending(a => a.OccurredAt)
            .Skip(safeOffset)
            .Take(safeLimit)
            .ToListAsync(ct);

        var actorIds = logs.Where(l => l.ActorUserId.HasValue).Select(l => l.ActorUserId!.Value).Distinct().ToList();
        var userLookup = actorIds.Count == 0
            ? new Dictionary<Guid, (string FullName, string Email)>()
            : await db.Users.AsNoTracking()
                .Where(u => actorIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => (u.FullName, u.Email), ct);

        var items = logs.Select(a =>
        {
            (string FullName, string Email) actor = default;
            var hasActor = a.ActorUserId.HasValue && userLookup.TryGetValue(a.ActorUserId.Value, out actor);
            return new
            {
                id = a.Id,
                actorUserId = a.ActorUserId,
                actorName = hasActor ? actor.FullName : "System",
                actorEmail = hasActor ? actor.Email : string.Empty,
                sourceApp = a.SourceApp,
                action = a.Action,
                entitySchema = a.EntitySchema,
                entityTable = a.EntityTable,
                entityId = a.EntityId,
                diffJson = a.DiffJson,
                occurredAt = a.OccurredAt.ToString("O"),
            };
        }).ToList();

        return Ok(new { total, items });
    }
}
