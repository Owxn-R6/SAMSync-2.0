using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>
/// What the connector tester, poller and outbound processor share: one rate limiter per connection (so a test, a poll
/// and a send all count against the same limit), the circuit breaker, secret scrubbing and the connection context.
/// </summary>
public sealed class ConnectorSyncSupport(
    IServiceScopeFactory scopeFactory,
    IConnectorAdapterRegistry adapterRegistry,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<ConnectorSyncWorker> logger,
    TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<Guid, ConnectionRateLimiter> _rateLimiters = new();
    private readonly string? _notifyEngineUrl = configuration["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
    private readonly string? _internalKey = configuration["INTERNAL_SERVICE_KEY"]?.Trim();

    public IServiceScopeFactory ScopeFactory => scopeFactory;
    public IConnectorAdapterRegistry AdapterRegistry => adapterRegistry;
    public ILogger<ConnectorSyncWorker> Logger => logger;
    public TimeProvider Time { get; } = timeProvider ?? TimeProvider.System;

    public static void RecordSuccess(
        SamSyncDbContext db,
        SharedPlatformConnection conn,
        DateTimeOffset now)
    {
        var wasNotClosed = !string.Equals(conn.CircuitState, "Closed", StringComparison.OrdinalIgnoreCase);

        conn.ConsecutiveFailures = 0;
        conn.CircuitState = "Closed";
        conn.CircuitOpenedAt = null;
        conn.LastError = null;
        conn.UpdatedAt = now;

        if (wasNotClosed)
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = null,
                SourceApp = "automation",
                Action = "PlatformConnectionCircuitClosed",
                EntitySchema = "shared",
                EntityTable = "platform_connections",
                EntityId = conn.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    conn.PlatformType,
                    connectionName = conn.ConnectionName,
                    circuitState = "Closed"
                }, JsonOptions),
                OccurredAt = now
            });
        }
    }

    /// <summary>Open, and not yet due another try. A poll let through closes the circuit if it works and restarts the wait if not.</summary>
    public static bool IsCircuitBlocking(SharedPlatformConnection conn, DateTimeOffset now)
        => string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase)
            && !(conn.CircuitOpenedAt + ConnectorSyncWorker.CircuitRetryAfter <= now);

    /// <summary>Counts a failure; true when this one tripped the circuit to Open (the caller then wakes the notify engine).</summary>
    public static async Task<bool> RecordFailureAsync(
        SamSyncDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        string scrubbedError,
        DateTimeOffset now,
        CancellationToken ct)
    {
        conn.ConsecutiveFailures += 1;
        conn.LastError = scrubbedError;
        conn.UpdatedAt = now;

        if (string.Equals(conn.CircuitState, "Open", StringComparison.OrdinalIgnoreCase))
        {
            conn.CircuitOpenedAt = now;   // the retry failed (or a Force Test did): wait again, without telling anyone twice
        }
        else if (conn.ConsecutiveFailures >= ConnectorSyncWorker.CircuitOpenFailureThreshold)
        {
            conn.CircuitState = "Open";
            conn.CircuitOpenedAt = now;

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = null,
                SourceApp = "automation",
                Action = "PlatformConnectionCircuitOpened",
                EntitySchema = "shared",
                EntityTable = "platform_connections",
                EntityId = conn.Id,
                DiffJson = SecretScrubber.Scrub(JsonSerializer.Serialize(new
                {
                    conn.PlatformType,
                    connectionName = conn.ConnectionName,
                    consecutiveFailures = conn.ConsecutiveFailures,
                    circuitState = "Open",
                    lastError = scrubbedError
                }, JsonOptions)),
                OccurredAt = now
            });

            if (bus is not null)
            {
                await bus.PublishAsync(
                    "automation",
                    "automation.connector.circuit_opened",
                    new
                    {
                        connectionId = conn.Id,
                        connectionName = conn.ConnectionName,
                        platformType = conn.PlatformType,
                        consecutiveFailures = conn.ConsecutiveFailures,
                        lastError = scrubbedError,
                        recipientRoles = new[] { "Admin" },
                        title = $"Connector Circuit Opened: {conn.ConnectionName}",
                        message = $"{conn.PlatformType} connection '{conn.ConnectionName}' failed {conn.ConsecutiveFailures} consecutive times and was tripped to Open.",
                        deepLinkUrl = "/connections"
                    },
                    correlationId: conn.Id.ToString("N"),
                    ct: ct);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Takes one request from the connection's per-minute allowance. On PostgreSQL the count lives in
    /// platform.connector_rate_windows (db/105), so every replica shares it (issue #27).
    /// shortcut: a window starts at its first request and resets a minute later, so up to twice the limit can pass across a
    /// reset; use a sliding log if a remote API ever objects.
    /// </summary>
    public async Task<bool> TryAcquireRateLimitAsync(SamSyncDbContext db, SharedPlatformConnection conn, CancellationToken ct)
    {
        var rpm = Math.Clamp(conn.RateLimitRpm <= 0 ? 60 : conn.RateLimitRpm, 1, 6000);
        if (!db.Database.IsNpgsql())
        {
            return _rateLimiters.GetOrAdd(conn.Id, _ => new ConnectionRateLimiter(Time)).TryAcquire(rpm);
        }

        // The row lock ON CONFLICT takes makes the check and the count one step, so two replicas can't both take the last place
        var taken = await db.Database.SqlQuery<int>($"""
            INSERT INTO platform.connector_rate_windows AS w (connection_id, window_start, used)
            VALUES ({conn.Id}, now(), 1)
            ON CONFLICT (connection_id) DO UPDATE
            SET window_start = CASE WHEN w.window_start <= now() - interval '1 minute' THEN now() ELSE w.window_start END,
                used = CASE WHEN w.window_start <= now() - interval '1 minute' THEN 1 ELSE w.used + 1 END
            WHERE w.window_start <= now() - interval '1 minute' OR w.used < {rpm}
            RETURNING 1 AS "Value"
            """).ToListAsync(ct);
        return taken.Count > 0;
    }

    public string ScrubMessage(string? message, ConnectorCredentials? creds)
    {
        var secrets = new List<string?>(5 + (creds?.CustomHeaders?.Count ?? 0))
        {
            creds?.ClientSecret,
            creds?.ApiKey,
            creds?.Password,
            creds?.BearerToken,
            creds?.RefreshToken,
            _internalKey
        };

        if (creds?.CustomHeaders is { Count: > 0 })
        {
            foreach (var headerValue in creds.CustomHeaders.Values)
            {
                secrets.Add(headerValue);
            }
        }

        var scrubbed = SecretScrubber.Scrub(message, [.. secrets]);
        return scrubbed.Length <= 2000 ? scrubbed : scrubbed[..2000] + "...";
    }

    // Same scrub as messages, on every piece of text in a preview, in case a platform echoes a key back in a name
    public ConnectorTestPreview? ScrubPreview(ConnectorTestPreview? preview, ConnectorCredentials? creds)
        => preview is null ? null : new ConnectorTestPreview(
            preview.Figures.Select(f => new ConnectorPreviewFigure(ScrubMessage(f.Label, creds), ScrubMessage(f.Value, creds))).ToList(),
            preview.Tables.Select(t => new ConnectorPreviewTable(
                ScrubMessage(t.Title, creds),
                t.Columns.Select(c => ScrubMessage(c, creds)).ToList(),
                t.Rows.Select(r => (IReadOnlyList<string>)r.Select(c => ScrubMessage(c, creds)).ToList()).ToList())).ToList(),
            preview.Problems.Select(p => ScrubMessage(p, creds)).ToList());

    /// <summary>A step-by-step test's steps, with any credential scrubbed out of their text (the adapters never put one there, but this makes sure).</summary>
    public IReadOnlyList<ConnectorTestStep>? ScrubSteps(IReadOnlyList<ConnectorTestStep>? steps, ConnectorCredentials? creds)
        => steps?.Select(s => s with { Text = ScrubMessage(s.Text, creds) }).ToList();

    public ConnectorConnectionContext BuildContext(
        SharedPlatformConnection conn,
        ConnectorCredentials? creds)
        => new(
            ConnectionId: conn.Id,
            PlatformType: conn.PlatformType,
            BaseUrl: conn.BaseUrl ?? string.Empty,
            AuthMode: conn.AuthMode,
            TenantOrSiteKey: conn.TenantOrSiteKey,
            Credentials: creds,
            MetadataJson: conn.MetadataJson)
        {
            OnRefreshTokenRotated = creds is null
                ? null
                : (newRefreshToken, ct) => SaveRotatedRefreshTokenAsync(conn.Id, conn.KeyVaultSecretRef, creds, newRefreshToken, ct),
        };

    /// <summary>
    /// Keeps a refresh token the platform rotated. Uses its own scope so it never saves the poll's half-done changes.
    /// A failure is logged, not thrown: the poll itself still has a valid access token.
    /// </summary>
    private async Task SaveRotatedRefreshTokenAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        ConnectorCredentials creds,
        string newRefreshToken,
        CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var store = scope.ServiceProvider.GetService<IConnectorSecretStore>();
            if (store is null) return;
            await store.SaveAsync(connectionId, keyVaultSecretRef, creds with { RefreshToken = newRefreshToken }, null, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not store the rotated refresh token for connection {ConnectionId}: {Error}",
                connectionId, ScrubMessage(ex.Message, creds));
        }
    }

    public void WakeNotifyEngineFireAndForget()
    {
        if (string.IsNullOrWhiteSpace(_notifyEngineUrl)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{_notifyEngineUrl}/api/outbox/process");
                if (!string.IsNullOrEmpty(_internalKey))
                {
                    req.Headers.Add("X-Internal-Key", _internalKey);
                }

                var client = httpClientFactory.CreateClient("notify-wake");
                using var _ = await client.SendAsync(req, cts.Token);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "NotifyEngine wake-up from ConnectorSyncWorker did not complete.");
            }
        });
    }

    private sealed class ConnectionRateLimiter(TimeProvider time)
    {
        private readonly object _gate = new();
        private readonly Queue<DateTimeOffset> _timestamps = new();

        public bool TryAcquire(int maxRequestsPerMinute)
        {
            var limit = Math.Clamp(maxRequestsPerMinute, 1, 6000);
            var now = time.GetUtcNow();
            var cutoff = now.AddMinutes(-1);

            lock (_gate)
            {
                while (_timestamps.Count > 0 && _timestamps.Peek() <= cutoff)
                {
                    _timestamps.Dequeue();
                }

                if (_timestamps.Count >= limit)
                {
                    return false;
                }

                _timestamps.Enqueue(now);
                return true;
            }
        }
    }
}
