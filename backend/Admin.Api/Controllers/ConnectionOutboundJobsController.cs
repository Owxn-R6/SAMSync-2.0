using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/connections")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
[LiveDataOnly]
public sealed class ConnectionOutboundJobsController(IServiceProvider services) : ConnectionsControllerBase
{
    public sealed record ProcessOutboundPayload(int BatchSize = 25);

    [HttpGet("outbound-jobs")]
    public async Task<IActionResult> ListOutboundJobs(
        [FromQuery] Guid? connectionId = null,
        [FromQuery] string? status = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, 200);
        var db = services.GetService<SamSyncDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var connInfo = store.Connections.ToDictionary(c => c.Id, c => new { c.ConnectionName, c.PlatformType });
                var query = store.OutboundSyncJobs.AsEnumerable();
                if (connectionId.HasValue) query = query.Where(j => j.ConnectionId == connectionId.Value);
                if (!string.IsNullOrWhiteSpace(status)) query = query.Where(j => string.Equals(j.Status, status.Trim(), StringComparison.OrdinalIgnoreCase));

                var jobs = query
                    .OrderByDescending(j => j.CreatedAt)
                    .Take(take)
                    .Select(j => ToOutboundJobDto(
                        j,
                        connInfo.TryGetValue(j.ConnectionId, out var c) ? c.ConnectionName : null,
                        connInfo.TryGetValue(j.ConnectionId, out var c2) ? c2.PlatformType : null,
                        store.ServiceNowCodeMappings))
                    .ToList();

                return Ok(new { jobs });
            }
        }

        var dbQuery = db.OutboundSyncJobs.AsNoTracking();
        if (connectionId.HasValue) dbQuery = dbQuery.Where(j => j.ConnectionId == connectionId.Value);
        if (!string.IsNullOrWhiteSpace(status)) dbQuery = dbQuery.Where(j => j.Status == status.Trim());

        var rows = await dbQuery
            .OrderByDescending(j => j.CreatedAt)
            .Take(take)
            .ToListAsync(ct);

        var connIds = rows.Select(r => r.ConnectionId).Distinct().ToList();
        var connMap = connIds.Count > 0
            ? await db.PlatformConnections.AsNoTracking()
                .Where(c => connIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => new { c.ConnectionName, c.PlatformType }, ct)
            : [];

        var codes = await db.ServiceNowCodeMappings.AsNoTracking().ToListAsync(ct);
        return Ok(new
        {
            jobs = rows.Select(j => ToOutboundJobDto(
                j,
                connMap.TryGetValue(j.ConnectionId, out var c) ? c.ConnectionName : null,
                connMap.TryGetValue(j.ConnectionId, out var c2) ? c2.PlatformType : null,
                codes)).ToList()
        });
    }

    [HttpPost("outbound-jobs/{jobId:guid}/retry")]
    public async Task<IActionResult> RetryOutboundJob(Guid jobId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var job = store.OutboundSyncJobs.FirstOrDefault(j => j.Id == jobId);
                if (job is null) return NotFound(new { error = "Outbound sync job not found." });

                if (!string.Equals(job.Status, "DeadLetter", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(job.Status, "Failed", StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(new { error = $"Only DeadLetter or Failed jobs can be retried (current status: {job.Status})." });
                }

                job.Status = "Pending";
                job.RetryCount = 0;
                job.NextAttemptAt = now;
                job.LastError = null;
                job.ProcessedAt = null;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "OutboundSyncJobRetried",
                    EntitySchema = "platform",
                    EntityTable = "outbound_sync_jobs",
                    EntityId = job.Id,
                    DiffJson = JsonSerializer.Serialize(new { job.ConnectionId, job.EntityTable, job.EntityId, status = "Pending" }, JsonOptions),
                    OccurredAt = now,
                });

                var conn = store.Connections.FirstOrDefault(c => c.Id == job.ConnectionId);
                return Ok(ToOutboundJobDto(job, conn?.ConnectionName, conn?.PlatformType));
            }
        }

        var entity = await db.OutboundSyncJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (entity is null) return NotFound(new { error = "Outbound sync job not found." });

        if (!string.Equals(entity.Status, "DeadLetter", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(entity.Status, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { error = $"Only DeadLetter or Failed jobs can be retried (current status: {entity.Status})." });
        }

        entity.Status = "Pending";
        entity.RetryCount = 0;
        entity.NextAttemptAt = now;
        entity.LastError = null;
        entity.ProcessedAt = null;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "OutboundSyncJobRetried",
            EntitySchema = "platform",
            EntityTable = "outbound_sync_jobs",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.ConnectionId, entity.EntityTable, entity.EntityId, status = "Pending" }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var dbConn = await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == entity.ConnectionId, ct);
        return Ok(ToOutboundJobDto(entity, dbConn?.ConnectionName, dbConn?.PlatformType));
    }

    [HttpPost("outbound-jobs/process")]
    public async Task<IActionResult> ProcessOutboundJobs([FromBody] ProcessOutboundPayload? payload, CancellationToken ct)
    {
        var batchSize = Math.Clamp(payload?.BatchSize ?? 25, 1, 25);
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.ProcessOutboundJobsJsonAsync(batchSize, ct),
                knownSecrets: []);
        }

        if (db is not null)
        {
            return AutoEngineUnavailable();
        }

        var now = DateTimeOffset.UtcNow;
        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            var dueJobs = store.OutboundSyncJobs
                .Where(j => (j.Status == "Pending" || j.Status == "Failed") && j.NextAttemptAt <= now)
                .OrderBy(j => j.NextAttemptAt)
                .Take(batchSize)
                .ToList();

            var jobResults = new List<object>(dueJobs.Count);
            foreach (var job in dueJobs)
            {
                job.Status = "Succeeded";
                job.LastError = null;
                job.ProcessedAt = now;
                if (string.IsNullOrWhiteSpace(job.ExternalId))
                {
                    job.ExternalId = $"SN-{job.Id.ToString("N")[..8].ToUpperInvariant()}";
                }
                job.ResponseJson = JsonSerializer.Serialize(new { externalId = job.ExternalId, demo = true }, JsonOptions);

                jobResults.Add(new
                {
                    jobId = job.Id,
                    connectionId = job.ConnectionId,
                    entityTable = job.EntityTable,
                    entityId = job.EntityId,
                    operation = job.Operation,
                    status = job.Status,
                    externalId = job.ExternalId,
                    externalNumber = job.ExternalId,
                    retryCount = job.RetryCount,
                    nextAttemptAt = job.NextAttemptAt.ToString("O"),
                    message = "Processed in demo mode.",
                });
            }

            return Ok(new
            {
                processedAt = now.ToString("O"),
                claimedCount = dueJobs.Count,
                succeededCount = dueJobs.Count,
                failedCount = 0,
                deadLetterCount = 0,
                deferredCount = 0,
                jobs = jobResults,
            });
        }
    }

    private static object ToOutboundJobDto(PlatformOutboundSyncJob j, string? connectionName, string? platformType,
        IReadOnlyCollection<ServiceNowCodeMapping>? codes = null)
    {
        var (payloadJson, unmapped) = platformType == "ServiceNow" && codes is not null
            ? ServiceNowCodes.Apply(j.PayloadJson, codes)
            : (j.PayloadJson, []);
        return new
        {
            id = j.Id,
            connectionId = j.ConnectionId,
            connectionName,
            platformType,
            sourceApp = j.SourceApp,
            entityTable = j.EntityTable,
            entityId = j.EntityId,
            operation = j.Operation,
            externalId = j.ExternalId,
            idempotencyKey = j.IdempotencyKey,
            payloadJson,
            unmapped,
            status = j.Status,
            retryCount = j.RetryCount,
            maxRetries = j.MaxRetries,
            nextAttemptAt = j.NextAttemptAt.ToString("O"),
            lastError = j.LastError,
            responseJson = j.ResponseJson,
            createdAt = j.CreatedAt.ToString("O"),
            processedAt = j.ProcessedAt?.ToString("O"),
        };
    }
}
