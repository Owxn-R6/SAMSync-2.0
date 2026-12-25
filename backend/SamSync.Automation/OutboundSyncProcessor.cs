using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;


namespace SamSync.Automation;

/// <summary>Sends queued outbound jobs (today only ServiceNow cases, whose sending stays off: see issue #21).</summary>
public sealed class OutboundSyncProcessor(ConnectorSyncSupport support)
{
    public const int MaxOutboundBatchSize = 25;

    /// <summary>
    /// Issue #27: a claimed job's next_attempt_at is pushed this far ahead. Every outcome sets it again, so one still
    /// Processing after it has passed was left by a replica that stopped, and is claimed again. Longer than a whole batch
    /// can take (25 sends at the HTTP timeout), so a slow replica's job is never sent twice.
    /// </summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromHours(1);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _outboundClaimLock = new(1, 1);

    public async Task<OutboundProcessResponse> ProcessOutboundAsync(
        int batchSize = MaxOutboundBatchSize,
        CancellationToken ct = default)
    {
        var clampedBatch = Math.Clamp(batchSize, 1, MaxOutboundBatchSize);
        var now = support.Time.GetUtcNow();

        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
        var bus = scope.ServiceProvider.GetService<IMessageBus>();

        List<PlatformOutboundSyncJob> claimedJobs;
        await _outboundClaimLock.WaitAsync(ct);
        try
        {
            claimedJobs = await ClaimDueOutboundJobsAsync(db, clampedBatch, now, ct);
        }
        finally
        {
            _outboundClaimLock.Release();
        }

        var results = new List<OutboundJobResultDto>(claimedJobs.Count);
        var succeededCount = 0;
        var failedCount = 0;
        var deadLetterCount = 0;
        var deferredCount = 0;

        foreach (var job in claimedJobs)
        {
            var processTime = support.Time.GetUtcNow();
            var conn = await db.PlatformConnections
                .FirstOrDefaultAsync(c => c.Id == job.ConnectionId && c.ArchivedAt == null, ct);

            if (conn is null || !conn.IsEnabled)
            {
                var err = conn is null
                    ? "Target platform connection was not found."
                    : "Target platform connection is disabled.";
                ApplyOutboundFailure(job, err, creds: null, processTime);
                await db.SaveChangesAsync(ct);

                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;

                results.Add(ToJobDto(job, null, err));
                continue;
            }

            if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
            {
                var deferMsg = "Deferred: target connection circuit breaker is Open.";
                job.Status = "Failed";
                job.LastError = deferMsg;
                job.NextAttemptAt = processTime.AddMinutes(5);
                await db.SaveChangesAsync(ct);
                deferredCount++;
                results.Add(ToJobDto(job, null, deferMsg));
                continue;
            }

            if (!await support.TryAcquireRateLimitAsync(db, conn, ct))
            {
                var rateMsg = $"Rate limit exceeded ({Math.Clamp(conn.RateLimitRpm, 1, 6000)} RPM); deferred.";
                job.Status = "Failed";
                job.LastError = rateMsg;
                job.NextAttemptAt = processTime.AddSeconds(30);
                await db.SaveChangesAsync(ct);
                deferredCount++;
                results.Add(ToJobDto(job, null, rateMsg));
                continue;
            }

            var adapter = support.AdapterRegistry.Resolve(conn.PlatformType);
            if (adapter is null)
            {
                var err = $"No connector adapter registered for platform '{conn.PlatformType}'.";
                ApplyOutboundFailure(job, err, creds: null, processTime);
                await db.SaveChangesAsync(ct);
                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;
                results.Add(ToJobDto(job, null, err));
                continue;
            }

            ConnectorCredentials? creds = null;
            try
            {
                creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var err = support.ScrubMessage($"Failed to retrieve connector credentials: {ex.Message}", null);
                ApplyOutboundFailure(job, err, null, processTime);
                var openedCircuit = await ConnectorSyncSupport.RecordFailureAsync(db, bus, conn, err, processTime, ct);
                await db.SaveChangesAsync(ct);
                if (openedCircuit)
                {
                    support.WakeNotifyEngineFireAndForget();
                }
                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;
                results.Add(ToJobDto(job, null, err));
                continue;
            }

            var effectiveOperation = job.Operation;
            var effectiveExternalId = job.ExternalId;
            if (string.Equals(job.EntityTable, "shared.cases", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(job.EntityTable, "cases", StringComparison.OrdinalIgnoreCase))
            {
                var caseRow = await db.Cases.AsNoTracking()
                    .Where(c => c.Id == job.EntityId)
                    .Select(c => new { c.ServicenowCaseId })
                    .FirstOrDefaultAsync(ct);

                if (!string.IsNullOrWhiteSpace(caseRow?.ServicenowCaseId))
                {
                    effectiveOperation = "Update";
                    effectiveExternalId = caseRow.ServicenowCaseId.Trim();
                    if (string.IsNullOrWhiteSpace(job.ExternalId))
                    {
                        job.ExternalId = effectiveExternalId;
                    }
                }
            }

            var ctx = support.BuildContext(conn, creds);
            var req = new ConnectorOutboundRequest(
                JobId: job.Id,
                EntityTable: job.EntityTable,
                EntityId: job.EntityId,
                Operation: effectiveOperation,
                ExternalId: effectiveExternalId,
                PayloadJson: job.PayloadJson,
                DatasetKey: ResolveOutboundDatasetKey(job.EntityTable));

            ConnectorOutboundResult outboundResult;
            try
            {
                outboundResult = await adapter.PushOutboundAsync(ctx, req, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                outboundResult = new ConnectorOutboundResult(
                    Succeeded: false,
                    ExternalId: job.ExternalId,
                    ExternalNumber: null,
                    HttpStatusCode: null,
                    ResponseJson: null,
                    Message: support.ScrubMessage(ex.Message, creds));
            }

            var scrubbedMsg = support.ScrubMessage(outboundResult.Message, creds);

            // Not a failure: it mustn't count towards the circuit breaker, which would stop the inbound sync too
            if (outboundResult.SendingDisabled)
            {
                job.Status = "NotSent";
                job.LastError = null;
                await db.SaveChangesAsync(ct);
                results.Add(ToJobDto(job, null, scrubbedMsg));
                continue;
            }

            if (outboundResult.Succeeded)
            {
                job.Status = "Succeeded";
                job.ProcessedAt = processTime;
                job.LastError = null;
                job.ResponseJson = outboundResult.ResponseJson;
                if (!string.IsNullOrWhiteSpace(outboundResult.ExternalId))
                {
                    job.ExternalId = outboundResult.ExternalId.Trim();
                }

                await WriteBackCanonicalOutboundAsync(db, conn, job, outboundResult, processTime, ct);
                ConnectorSyncSupport.RecordSuccess(db, conn, processTime);
                await db.SaveChangesAsync(ct);

                succeededCount++;
                results.Add(ToJobDto(job, outboundResult.ExternalNumber, scrubbedMsg));
            }
            else
            {
                ApplyOutboundFailure(job, scrubbedMsg, creds, processTime);
                var openedCircuit = await ConnectorSyncSupport.RecordFailureAsync(db, bus, conn, scrubbedMsg, processTime, ct);
                await db.SaveChangesAsync(ct);

                if (openedCircuit)
                {
                    support.WakeNotifyEngineFireAndForget();
                }

                if (job.Status == "DeadLetter") deadLetterCount++;
                else failedCount++;

                results.Add(ToJobDto(job, null, scrubbedMsg));
            }
        }

        return new OutboundProcessResponse(
            ProcessedAt: support.Time.GetUtcNow(),
            ClaimedCount: claimedJobs.Count,
            SucceededCount: succeededCount,
            FailedCount: failedCount,
            DeadLetterCount: deadLetterCount,
            DeferredCount: deferredCount,
            Jobs: results);
    }

    private static async Task<List<PlatformOutboundSyncJob>> ClaimDueOutboundJobsAsync(
        PlatformDbContext db,
        int batchSize,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var conn = db.Database.GetDbConnection();
                if (conn.State != ConnectionState.Open)
                {
                    await conn.OpenAsync(ct);
                }

                var claimedIds = new List<Guid>(batchSize);
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx.GetDbTransaction();
                    cmd.CommandText = """
                        UPDATE platform.outbound_sync_jobs
                        SET status = 'Processing', next_attempt_at = @leaseUntil
                        WHERE id IN (
                            SELECT id
                            FROM platform.outbound_sync_jobs
                            WHERE status IN ('Pending', 'Failed', 'Processing')
                              AND next_attempt_at <= @now
                            ORDER BY next_attempt_at ASC, created_at ASC
                            LIMIT @batchSize
                            FOR UPDATE SKIP LOCKED
                        )
                        RETURNING id;
                        """;

                    var pNow = cmd.CreateParameter();
                    pNow.ParameterName = "@now";
                    pNow.Value = now;
                    cmd.Parameters.Add(pNow);

                    var pBatch = cmd.CreateParameter();
                    pBatch.ParameterName = "@batchSize";
                    pBatch.Value = batchSize;
                    cmd.Parameters.Add(pBatch);

                    var pLease = cmd.CreateParameter();
                    pLease.ParameterName = "@leaseUntil";
                    pLease.Value = now + ClaimLease;
                    cmd.Parameters.Add(pLease);

                    await using var reader = await cmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        claimedIds.Add(reader.GetGuid(0));
                    }
                }

                if (claimedIds.Count == 0)
                {
                    await tx.CommitAsync(ct);
                    return [];
                }

                var jobs = await db.OutboundSyncJobs
                    .Where(j => claimedIds.Contains(j.Id))
                    .OrderBy(j => j.NextAttemptAt)
                    .ThenBy(j => j.CreatedAt)
                    .ToListAsync(ct);

                await tx.CommitAsync(ct);
                return jobs;
            });
        }

        // InMemory EF Core fallback (synchronized via _outboundClaimLock)
        var dueJobs = await db.OutboundSyncJobs
            .Where(j => (j.Status == "Pending" || j.Status == "Failed" || j.Status == "Processing") && j.NextAttemptAt <= now)
            .OrderBy(j => j.NextAttemptAt)
            .ThenBy(j => j.CreatedAt)
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var job in dueJobs)
        {
            job.Status = "Processing";
            job.NextAttemptAt = now + ClaimLease;
        }

        if (dueJobs.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return dueJobs;
    }

    private static async Task WriteBackCanonicalOutboundAsync(
        PlatformDbContext db,
        SharedPlatformConnection conn,
        PlatformOutboundSyncJob job,
        ConnectorOutboundResult result,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (!string.Equals(conn.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!string.Equals(job.EntityTable, "shared.cases", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(job.EntityTable, "cases", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var caseEntity = await db.Cases.FirstOrDefaultAsync(c => c.Id == job.EntityId, ct);
        if (caseEntity is null)
        {
            return;
        }

        var changed = false;
        if (!string.IsNullOrWhiteSpace(result.ExternalId) &&
            (string.Equals(job.Operation, "Create", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(caseEntity.ServicenowCaseId)))
        {
            caseEntity.ServicenowCaseId = result.ExternalId.Trim();
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(result.ExternalNumber) &&
            string.IsNullOrWhiteSpace(caseEntity.CaseNumber))
        {
            caseEntity.CaseNumber = result.ExternalNumber.Trim();
            changed = true;
        }

        if (changed)
        {
            caseEntity.UpdatedAt = now;
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = null,
                SourceApp = "automation",
                Action = "CaseOutboundSynced",
                EntitySchema = "shared",
                EntityTable = "cases",
                EntityId = caseEntity.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    jobId = job.Id,
                    connectionId = conn.Id,
                    servicenowCaseId = caseEntity.ServicenowCaseId,
                    caseNumber = caseEntity.CaseNumber
                }, JsonOptions),
                OccurredAt = now
            });
        }
    }

    public void ApplyOutboundFailure(
        PlatformOutboundSyncJob job,
        string errorMessage,
        ConnectorCredentials? creds,
        DateTimeOffset now)
    {
        var scrubbed = support.ScrubMessage(errorMessage, creds);
        job.RetryCount += 1;
        job.LastError = string.IsNullOrWhiteSpace(scrubbed) ? "Outbound push failed." : scrubbed;

        var effectiveMax = job.MaxRetries > 0 ? job.MaxRetries : 5;
        if (job.RetryCount >= effectiveMax)
        {
            job.Status = "DeadLetter";
            job.ProcessedAt = now;
        }
        else
        {
            job.Status = "Failed";
            var backoffSeconds = Math.Min(3600, (int)Math.Pow(2, job.RetryCount) * 15);
            job.NextAttemptAt = now.AddSeconds(backoffSeconds);
        }
    }

    public static string ResolveOutboundDatasetKey(string? entityTable)
    {
        if (string.IsNullOrWhiteSpace(entityTable)) return "cases";
        return entityTable.Trim().ToLowerInvariant() switch
        {
            "shared.cases" or "cases" => "cases",
            "shared.contacts" or "contacts" => "contacts",
            "shared.accounts" or "accounts" => "accounts",
            _ => entityTable.Trim()
        };
    }

    private static OutboundJobResultDto ToJobDto(
        PlatformOutboundSyncJob job,
        string? externalNumber,
        string message)
        => new(
            JobId: job.Id,
            ConnectionId: job.ConnectionId,
            EntityTable: job.EntityTable,
            EntityId: job.EntityId,
            Operation: job.Operation,
            Status: job.Status,
            ExternalId: job.ExternalId,
            ExternalNumber: externalNumber,
            RetryCount: job.RetryCount,
            NextAttemptAt: job.NextAttemptAt,
            Message: message);
}
