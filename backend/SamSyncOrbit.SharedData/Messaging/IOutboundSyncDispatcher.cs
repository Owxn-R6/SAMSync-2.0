using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData.Messaging;

public sealed record OutboundSyncJobRequest(
    Guid ConnectionId,
    string SourceApp,
    string EntityTable,
    Guid EntityId,
    string Operation,
    string? ExternalId,
    string IdempotencyKey,
    object Payload,
    string Status = "Pending");

public interface IOutboundSyncDispatcher
{
    Task<Guid> EnqueueAsync(OutboundSyncJobRequest request, CancellationToken ct = default);
}

public sealed class PostgresOutboundSyncDispatcher : IOutboundSyncDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient SharedNudgeClient = new() { Timeout = TimeSpan.FromSeconds(5) };

    private readonly PlatformDbContext _db;
    private readonly ILogger<PostgresOutboundSyncDispatcher>? _logger;
    private readonly HttpClient _httpClient;
    private readonly string? _autoEngineUrl;
    private readonly string? _internalKey;

    [ActivatorUtilitiesConstructor]
    public PostgresOutboundSyncDispatcher(
        PlatformDbContext db,
        IConfiguration? configuration = null,
        ILogger<PostgresOutboundSyncDispatcher>? logger = null)
        : this(db, configuration, logger, null)
    {
    }

    public PostgresOutboundSyncDispatcher(
        PlatformDbContext db,
        IConfiguration? configuration,
        ILogger<PostgresOutboundSyncDispatcher>? logger,
        HttpClient? httpClient)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _logger = logger;
        _httpClient = httpClient ?? SharedNudgeClient;
        _autoEngineUrl = configuration?["AUTO_ENGINE_URL"]?.Trim().TrimEnd('/');
        _internalKey = configuration?["INTERNAL_SERVICE_KEY"]?.Trim();
    }

    public async Task<Guid> EnqueueAsync(OutboundSyncJobRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ConnectionId == Guid.Empty)
            throw new ArgumentException("ConnectionId must not be empty.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.SourceApp))
            throw new ArgumentException("SourceApp is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.EntityTable))
            throw new ArgumentException("EntityTable is required.", nameof(request));
        if (request.EntityId == Guid.Empty)
            throw new ArgumentException("EntityId must not be empty.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Operation))
            throw new ArgumentException("Operation is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            throw new ArgumentException("IdempotencyKey is required.", nameof(request));

        var idempotencyKey = request.IdempotencyKey.Trim();

        var existingId = await _db.OutboundSyncJobs
            .AsNoTracking()
            .Where(j => j.IdempotencyKey == idempotencyKey)
            .Select(j => (Guid?)j.Id)
            .FirstOrDefaultAsync(ct);

        if (existingId.HasValue)
        {
            return existingId.Value;
        }

        var now = DateTimeOffset.UtcNow;
        var job = new PlatformOutboundSyncJob
        {
            Id = Guid.NewGuid(),
            ConnectionId = request.ConnectionId,
            SourceApp = request.SourceApp.Trim(),
            EntityTable = request.EntityTable.Trim(),
            EntityId = request.EntityId,
            Operation = request.Operation.Trim(),
            ExternalId = string.IsNullOrWhiteSpace(request.ExternalId) ? null : request.ExternalId.Trim(),
            IdempotencyKey = idempotencyKey,
            PayloadJson = SerializePayload(request.Payload),
            Status = request.Status,
            RetryCount = 0,
            MaxRetries = 5,
            NextAttemptAt = now,
            CreatedAt = now,
        };

        _db.OutboundSyncJobs.Add(job);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueIdempotencyViolation(ex))
        {
            _db.Entry(job).State = EntityState.Detached;

            var winningId = await _db.OutboundSyncJobs
                .AsNoTracking()
                .Where(j => j.IdempotencyKey == idempotencyKey)
                .Select(j => (Guid?)j.Id)
                .FirstOrDefaultAsync(ct);

            if (winningId.HasValue)
            {
                return winningId.Value;
            }

            throw;
        }

        if (job.Status == "Pending") NudgeAutoEngineFireAndForget();
        return job.Id;
    }

    private void NudgeAutoEngineFireAndForget()
    {
        if (string.IsNullOrWhiteSpace(_autoEngineUrl)) return;

        var targetUrl = $"{_autoEngineUrl}/api/connectors/outbound/process";
        var internalKey = _internalKey;
        var client = _httpClient;
        var logger = _logger;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var req = new HttpRequestMessage(HttpMethod.Post, targetUrl);
                if (!string.IsNullOrEmpty(internalKey))
                {
                    req.Headers.Add("X-Internal-Key", internalKey);
                }

                using var _ = await client.SendAsync(req, cts.Token);
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "AutoEngine outbound nudge to {Url} did not complete (poller will process pending job).", targetUrl);
            }
        });
    }

    private static string SerializePayload(object? payload)
    {
        if (payload is null) return "{}";
        if (payload is string raw)
        {
            var trimmed = raw.Trim();
            if ((trimmed.StartsWith('{') && trimmed.EndsWith('}')) ||
                (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
            {
                try
                {
                    using var _ = JsonDocument.Parse(trimmed);
                    return trimmed;
                }
                catch (JsonException)
                {
                    // Fall through to JSON-encode as string
                }
            }
        }

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static bool IsUniqueIdempotencyViolation(DbUpdateException ex)
        => ex.InnerException is PostgresException pg &&
           pg.SqlState == PostgresErrorCodes.UniqueViolation &&
           (string.IsNullOrEmpty(pg.ConstraintName) ||
            string.Equals(pg.ConstraintName, "uq_outbound_sync_jobs_idempotency", StringComparison.OrdinalIgnoreCase));
}

public sealed class NoOpOutboundSyncDispatcher : IOutboundSyncDispatcher
{
    public Task<Guid> EnqueueAsync(OutboundSyncJobRequest request, CancellationToken ct = default)
        => Task.FromResult(Guid.NewGuid());
}
