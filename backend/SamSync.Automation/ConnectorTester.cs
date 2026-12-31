using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;


namespace SamSync.Automation;

/// <summary>Connection tests: saved, draft (from the edit form) and all at once, plus the OAuth sign-in that a test depends on.</summary>
public sealed class ConnectorTester(ConnectorSyncSupport support)
{
    private const int MaxTestAllParallelism = 4;

    public async Task<ConnectorTestResponse?> TestConnectionAsync(
        Guid connectionId,
        string testMode = "Saved",
        string? triggeredBy = null,
        CancellationToken ct = default)
    {
        using var scope = support.ScopeFactory.CreateScope();
        return await TestConnectionWithScopeAsync(scope.ServiceProvider, connectionId, testMode, triggeredBy, ct);
    }

    public async Task<ConnectorTestResponse> TestDraftAsync(
        TestDraftConnectorRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = support.Time.GetUtcNow();
        var platformType = request.PlatformType?.Trim() ?? string.Empty;
        var adapter = support.AdapterRegistry.Resolve(platformType);
        if (adapter is null)
        {
            return new ConnectorTestResponse(
                ConnectionId: request.ConnectionId ?? Guid.Empty,
                PlatformType: platformType,
                ConnectionName: "Draft",
                TestMode: "Draft",
                Succeeded: false,
                Status: "Failed",
                HttpStatusCode: null,
                LatencyMs: 0,
                Message: $"Unsupported platformType '{platformType}'.",
                BlockedBySsrf: false,
                RateLimited: false,
                CircuitState: "Closed",
                ConsecutiveFailures: 0,
                TestedAt: now);
        }

        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<SamSyncDbContext>();
        var secretStore = scope.ServiceProvider.GetService<IConnectorSecretStore>();

        ConnectorCredentials? creds = request.Credentials;
        Guid? logConnectionId = null;

        if (request.ConnectionId.HasValue && request.ConnectionId.Value != Guid.Empty && db is not null)
        {
            var existingConn = await db.PlatformConnections.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ConnectionId.Value && c.ArchivedAt == null, ct);

            if (existingConn is not null)
            {
                logConnectionId = existingConn.Id;
                if (creds is not null && string.IsNullOrWhiteSpace(creds.RefreshToken) && secretStore is not null &&
                    string.Equals(request.AuthMode?.Trim(), ConnectorAdapterBase.AuthorizationCodeAuthMode, StringComparison.OrdinalIgnoreCase))
                {
                    // The edit form never holds the refresh token, so a draft test of a signed-in connection reuses the stored one.
                    try
                    {
                        var stored = await secretStore.GetAsync(existingConn.Id, existingConn.KeyVaultSecretRef, ct);
                        if (!string.IsNullOrWhiteSpace(stored?.RefreshToken))
                        {
                            creds = creds with { RefreshToken = stored.RefreshToken };
                        }
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        support.Logger.LogWarning(ex, "Could not load stored sign-in during draft test for {ConnectionId}.", existingConn.Id);
                    }
                }

                if (creds is null && secretStore is not null)
                {
                    try
                    {
                        creds = await secretStore.GetAsync(existingConn.Id, existingConn.KeyVaultSecretRef, ct);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        support.Logger.LogWarning(ex, "Could not load stored credentials during draft test for {ConnectionId}.", existingConn.Id);
                    }
                }
            }
        }

        var ctx = new ConnectorConnectionContext(
            ConnectionId: logConnectionId ?? Guid.Empty,
            PlatformType: adapter.PlatformType,
            BaseUrl: request.BaseUrl?.Trim() ?? string.Empty,
            AuthMode: string.IsNullOrWhiteSpace(request.AuthMode) ? "OAuthClientCredentials" : request.AuthMode.Trim(),
            TenantOrSiteKey: string.IsNullOrWhiteSpace(request.TenantOrSiteKey) ? null : request.TenantOrSiteKey.Trim(),
            Credentials: creds,
            MetadataJson: string.IsNullOrWhiteSpace(request.MetadataJson) ? "{}" : request.MetadataJson);

        ConnectorTestResult result;
        try
        {
            result = await adapter.TestConnectionAsync(ctx, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result = new ConnectorTestResult(false, null, 0, support.ScrubMessage(ex.Message, creds));
        }

        var scrubbedMsg = support.ScrubMessage(result.Message, creds);
        var status = result.Succeeded ? "Succeeded" : (result.BlockedBySsrf ? "Blocked" : "Failed");

        if (db is not null && logConnectionId.HasValue)
        {
            db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
            {
                Id = Guid.NewGuid(),
                ConnectionId = logConnectionId.Value,
                PlatformType = adapter.PlatformType,
                TestMode = "Draft",
                Status = status,
                HttpStatusCode = result.HttpStatusCode,
                LatencyMs = Math.Max(0, result.LatencyMs),
                Message = scrubbedMsg,
                TriggeredBy = string.IsNullOrWhiteSpace(request.TriggeredBy) ? null : request.TriggeredBy.Trim(),
                TestedAt = now
            });
            await db.SaveChangesAsync(ct);
        }

        return new ConnectorTestResponse(
            ConnectionId: logConnectionId ?? Guid.Empty,
            PlatformType: adapter.PlatformType,
            ConnectionName: "Draft",
            TestMode: "Draft",
            Succeeded: result.Succeeded,
            Status: status,
            HttpStatusCode: result.HttpStatusCode,
            LatencyMs: Math.Max(0, result.LatencyMs),
            Message: scrubbedMsg,
            BlockedBySsrf: result.BlockedBySsrf,
            RateLimited: false,
            CircuitState: "Closed",
            ConsecutiveFailures: 0,
            TestedAt: now,
            Steps: support.ScrubSteps(result.Steps, creds),
            Preview: support.ScrubPreview(result.Preview, creds));
    }

    public async Task<BulkTestResponse> TestAllAsync(
        string? triggeredBy = null,
        bool includeDisabled = false,
        string? platformType = null,
        CancellationToken ct = default)
    {
        List<Guid> connectionIds;
        using (var scope = support.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            var query = db.PlatformConnections.AsNoTracking()
                .Where(c => c.ArchivedAt == null);

            if (!includeDisabled)
            {
                query = query.Where(c => c.IsEnabled);
            }

            if (!string.IsNullOrWhiteSpace(platformType))
            {
                var filterPlatform = platformType.Trim();
                query = query.Where(c => c.PlatformType == filterPlatform);
            }

            connectionIds = await query
                .OrderBy(c => c.PlatformType)
                .ThenBy(c => c.ConnectionName)
                .Select(c => c.Id)
                .ToListAsync(ct);
        }

        var results = new ConcurrentBag<ConnectorTestResponse>();
        using var gate = new SemaphoreSlim(MaxTestAllParallelism, MaxTestAllParallelism);

        var tasks = connectionIds.Select(async id =>
        {
            await gate.WaitAsync(ct);
            try
            {
                using var taskScope = support.ScopeFactory.CreateScope();
                var res = await TestConnectionWithScopeAsync(taskScope.ServiceProvider, id, "ForceAll", triggeredBy, ct);
                if (res is not null)
                {
                    results.Add(res);
                }
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);

        var ordered = results
            .OrderBy(r => r.PlatformType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ConnectionName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BulkTestResponse(
            Total: ordered.Count,
            Succeeded: ordered.Count(r => r.Status == "Succeeded"),
            Failed: ordered.Count(r => r.Status == "Failed"),
            Blocked: ordered.Count(r => r.Status == "Blocked"),
            TestedAt: support.Time.GetUtcNow(),
            Results: ordered);
    }

    private async Task<ConnectorTestResponse?> TestConnectionWithScopeAsync(
        IServiceProvider scopedServices,
        Guid connectionId,
        string testMode,
        string? triggeredBy,
        CancellationToken ct)
    {
        var db = scopedServices.GetRequiredService<SamSyncDbContext>();
        var secretStore = scopedServices.GetRequiredService<IConnectorSecretStore>();
        var bus = scopedServices.GetService<IMessageBus>();

        var conn = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId && c.ArchivedAt == null, ct);
        if (conn is null)
        {
            return null;
        }

        var now = support.Time.GetUtcNow();
        var adapter = support.AdapterRegistry.Resolve(conn.PlatformType);
        if (adapter is null)
        {
            // Nothing to test: a retired platform isn't recorded as failing
            return new ConnectorTestResponse(
                conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
                Succeeded: false, Status: "Blocked", HttpStatusCode: null, LatencyMs: 0,
                Message: $"Sync no longer reads '{conn.PlatformType}' connections. Switch it off or archive it.",
                BlockedBySsrf: false, RateLimited: false,
                CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now);
        }

        if (!await support.TryAcquireRateLimitAsync(db, conn, ct))
        {
            var msg = $"Local rate limit exceeded ({Math.Clamp(conn.RateLimitRpm, 1, 6000)} RPM).";
            db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
            {
                Id = Guid.NewGuid(),
                ConnectionId = conn.Id,
                PlatformType = conn.PlatformType,
                TestMode = testMode,
                Status = "Blocked",
                HttpStatusCode = 429,
                LatencyMs = 0,
                Message = msg,
                TriggeredBy = triggeredBy,
                TestedAt = now
            });
            await db.SaveChangesAsync(ct);

            return new ConnectorTestResponse(
                conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
                Succeeded: false, Status: "Blocked", HttpStatusCode: 429, LatencyMs: 0,
                Message: msg, BlockedBySsrf: false, RateLimited: true,
                CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now);
        }

        ConnectorCredentials? creds = null;
        try
        {
            creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var msg = support.ScrubMessage($"Failed to load connector credentials: {ex.Message}", null);
            return await FinalizeTestFailureAsync(db, bus, conn, testMode, triggeredBy, null, 0, msg, blockedBySsrf: false, creds: null, now, ct);
        }

        var ctx = support.BuildContext(conn, creds);
        ConnectorTestResult result;
        try
        {
            result = await adapter.TestConnectionAsync(ctx, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result = new ConnectorTestResult(false, null, 0, support.ScrubMessage(ex.Message, creds));
        }

        var scrubbedMsg = support.ScrubMessage(result.Message, creds);
        if (result.Succeeded)
        {
            conn.LastTestedAt = now;
            conn.LastTestStatus = "Succeeded";
            conn.UpdatedAt = now;
            ConnectorSyncSupport.RecordSuccess(db, conn, now);

            db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
            {
                Id = Guid.NewGuid(),
                ConnectionId = conn.Id,
                PlatformType = conn.PlatformType,
                TestMode = testMode,
                Status = "Succeeded",
                HttpStatusCode = result.HttpStatusCode,
                LatencyMs = Math.Max(0, result.LatencyMs),
                Message = scrubbedMsg,
                TriggeredBy = triggeredBy,
                TestedAt = now
            });

            await db.SaveChangesAsync(ct);

            return new ConnectorTestResponse(
                conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
                Succeeded: true, Status: "Succeeded", HttpStatusCode: result.HttpStatusCode,
                LatencyMs: Math.Max(0, result.LatencyMs), Message: scrubbedMsg,
                BlockedBySsrf: false, RateLimited: false,
                CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now,
                Steps: support.ScrubSteps(result.Steps, creds),
                Preview: support.ScrubPreview(result.Preview, creds));
        }

        var failed = await FinalizeTestFailureAsync(
            db, bus, conn, testMode, triggeredBy,
            result.HttpStatusCode, result.LatencyMs, scrubbedMsg,
            result.BlockedBySsrf, creds, now, ct);
        return failed with { Steps = support.ScrubSteps(result.Steps, creds) };
    }

    private async Task<ConnectorTestResponse> FinalizeTestFailureAsync(
        SamSyncDbContext db,
        IMessageBus? bus,
        SharedPlatformConnection conn,
        string testMode,
        string? triggeredBy,
        int? httpStatusCode,
        int latencyMs,
        string scrubbedMessage,
        bool blockedBySsrf,
        ConnectorCredentials? creds,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var finalMsg = support.ScrubMessage(scrubbedMessage, creds);
        var status = blockedBySsrf ? "Blocked" : "Failed";

        conn.LastTestedAt = now;
        conn.LastTestStatus = status;
        conn.UpdatedAt = now;

        var openedCircuit = await ConnectorSyncSupport.RecordFailureAsync(db, bus, conn, finalMsg, now, ct);

        db.ConnectorTestLogs.Add(new PlatformConnectorTestLog
        {
            Id = Guid.NewGuid(),
            ConnectionId = conn.Id,
            PlatformType = conn.PlatformType,
            TestMode = testMode,
            Status = status,
            HttpStatusCode = httpStatusCode,
            LatencyMs = Math.Max(0, latencyMs),
            Message = finalMsg,
            TriggeredBy = triggeredBy,
            TestedAt = now
        });

        await db.SaveChangesAsync(ct);

        if (openedCircuit)
        {
            support.WakeNotifyEngineFireAndForget();
        }

        return new ConnectorTestResponse(
            conn.Id, conn.PlatformType, conn.ConnectionName, testMode,
            Succeeded: false, Status: status, HttpStatusCode: httpStatusCode,
            LatencyMs: Math.Max(0, latencyMs), Message: finalMsg,
            BlockedBySsrf: blockedBySsrf, RateLimited: false,
            CircuitState: conn.CircuitState, ConsecutiveFailures: conn.ConsecutiveFailures, TestedAt: now);
    }

    /// <summary>
    /// Finishes an OAuth authorization-code sign-in for a saved connection: swaps the code for tokens and stores
    /// only the refresh token, encrypted with the rest of the connection's credentials.
    /// </summary>
    public async Task<OAuthSignInResponse?> ExchangeOAuthCodeAsync(
        Guid connectionId,
        string code,
        string redirectUri,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        using var scope = support.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<SamSyncDbContext>();
        var secretStore = scope.ServiceProvider.GetService<IConnectorSecretStore>();
        if (db is null || secretStore is null)
        {
            return new OAuthSignInResponse(connectionId, false, null, "The credential store is not configured.");
        }

        var conn = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == connectionId && c.ArchivedAt == null, ct);
        if (conn is null) return null;

        if (!string.Equals(conn.AuthMode?.Trim(), ConnectorAdapterBase.AuthorizationCodeAuthMode, StringComparison.OrdinalIgnoreCase))
        {
            return new OAuthSignInResponse(conn.Id, false, null, "Set the connection's auth mode to OAuthAuthorizationCode before signing in.");
        }

        if (support.AdapterRegistry.Resolve(conn.PlatformType) is not IOAuthAuthorizationCodeAdapter oauthAdapter)
        {
            return new OAuthSignInResponse(conn.Id, false, null, $"Sign-in is not supported for platform '{conn.PlatformType}'.");
        }

        var creds = await secretStore.GetAsync(conn.Id, conn.KeyVaultSecretRef, ct);
        var ctx = support.BuildContext(conn, creds);
        OAuthCodeExchangeResult result;
        try
        {
            result = await oauthAdapter.ExchangeAuthorizationCodeAsync(ctx, code, redirectUri, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new OAuthSignInResponse(conn.Id, false, null, support.ScrubMessage($"Sign-in failed: {ex.Message}", creds));
        }

        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.RefreshToken) || creds is null)
        {
            return new OAuthSignInResponse(conn.Id, false, result.HttpStatusCode, support.ScrubMessage(result.Message, creds));
        }

        var meta = await secretStore.SaveAsync(conn.Id, conn.KeyVaultSecretRef, creds with { RefreshToken = result.RefreshToken }, actorUserId, ct);
        conn.HasCredentials = meta.HasCredentials;
        conn.ClientIdDisplay = meta.ClientIdDisplay;
        conn.SecretHint = meta.SecretHint;
        conn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return new OAuthSignInResponse(conn.Id, true, result.HttpStatusCode, "Signed in. Polls now run as the account that signed in.");
    }
}
