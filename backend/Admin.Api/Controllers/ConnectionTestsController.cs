using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/connections")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
[LiveDataOnly]
public sealed class ConnectionTestsController(IServiceProvider services) : ConnectionsControllerBase
{
    public sealed record TestDraftPayload(
        Guid? ConnectionId,
        string PlatformType,
        string BaseUrl,
        string? AuthMode = null,
        string? TenantOrSiteKey = null,
        string? MetadataJson = null,
        SaveCredentialsPayload? Credentials = null);

    public sealed record TestAllPayload(
        bool IncludeDisabled = false,
        string? PlatformType = null);

    [HttpPost("{id:guid}/test")]
    public async Task<IActionResult> TestConnection(Guid id, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.TestConnectorJsonAsync(id, CurrentActor(), ct),
                knownSecrets: []);
        }

        if (db is not null)
        {
            return AutoEngineUnavailable();
        }

        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            var conn = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
            if (conn is null) return NotFound(new { error = "Platform connection not found." });

            var result = SimulateDemoTest(store, conn, "Saved", CurrentActor(), DateTimeOffset.UtcNow);
            return Ok(result);
        }
    }

    [HttpPost("test-draft")]
    public async Task<IActionResult> TestDraft([FromBody] TestDraftPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.PlatformType) || string.IsNullOrWhiteSpace(payload.BaseUrl))
        {
            return BadRequest(new { error = "platformType and baseUrl are required." });
        }

        var matchedPlatform = ValidPlatformTypes.FirstOrDefault(
            t => string.Equals(t, payload.PlatformType.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matchedPlatform is null)
        {
            return BadRequest(new { error = "Invalid platformType." });
        }

        if (!Uri.TryCreate(payload.BaseUrl.Trim(), UriKind.Absolute, out var uri) ||
            !IsAllowedScheme(uri))
        {
            return BadRequest(new { error = "Base URL must be a valid HTTP or HTTPS URL (smtp:// for email)." });
        }

        if (!TryValidateOutboundService(matchedPlatform, payload.BaseUrl, payload.TenantOrSiteKey, payload.Credentials, out var serviceError))
        {
            return BadRequest(new { error = serviceError });
        }

        if (!TryValidateSnowAtlas(matchedPlatform, payload.BaseUrl, payload.TenantOrSiteKey, out var atlasError))
        {
            return BadRequest(new { error = atlasError });
        }

        var hasNewCreds = TryBuildCredentials(payload.Credentials, out var creds);
        var knownSecrets = CollectSecrets(creds);

        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();

        if (autoClient.IsConfigured)
        {
            var forward = new
            {
                connectionId = payload.ConnectionId,
                platformType = matchedPlatform,
                baseUrl = payload.BaseUrl.Trim(),
                authMode = string.IsNullOrWhiteSpace(payload.AuthMode) ? "OAuthClientCredentials" : NormalizeAuthMode(payload.AuthMode),
                tenantOrSiteKey = NullIfBlank(payload.TenantOrSiteKey),
                metadataJson = string.IsNullOrWhiteSpace(payload.MetadataJson) ? "{}" : payload.MetadataJson.Trim(),
                triggeredBy = CurrentActor(),
                credentials = hasNewCreds ? creds : null,
            };

            return await ProxyToAutoEngineAsync(
                () => autoClient.TestDraftConnectorJsonAsync(forward, ct),
                knownSecrets);
        }

        if (db is not null)
        {
            return AutoEngineUnavailable();
        }

        var now = DateTimeOffset.UtcNow;
        var blockedBySsrf = (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != "smtp") || !string.IsNullOrEmpty(uri.UserInfo);
        var succeeded = !blockedBySsrf;
        var status = succeeded ? "Succeeded" : "Blocked";
        var message = blockedBySsrf
            ? "Blocked by SSRF policy: HTTPS without embedded userinfo is required."
            : $"Demo draft connection check succeeded for {matchedPlatform} ({uri.Host}).";

        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            if (payload.ConnectionId.HasValue && payload.ConnectionId.Value != Guid.Empty &&
                store.Connections.Any(c => c.Id == payload.ConnectionId.Value && c.ArchivedAt == null))
            {
                store.ConnectorTestLogs.Insert(0, new PlatformConnectorTestLog
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = payload.ConnectionId.Value,
                    PlatformType = matchedPlatform,
                    TestMode = "Draft",
                    Status = status,
                    HttpStatusCode = succeeded ? 200 : null,
                    LatencyMs = succeeded ? 74 : 0,
                    Message = SecretScrubber.Scrub(message, knownSecrets),
                    TriggeredBy = CurrentActor(),
                    TestedAt = now,
                });
            }
        }

        return Ok(new
        {
            connectionId = payload.ConnectionId ?? Guid.Empty,
            platformType = matchedPlatform,
            connectionName = "Draft",
            testMode = "Draft",
            succeeded,
            status,
            httpStatusCode = succeeded ? 200 : (int?)null,
            latencyMs = succeeded ? 74 : 0,
            message = SecretScrubber.Scrub(message, knownSecrets),
            blockedBySsrf,
            rateLimited = false,
            circuitState = "Closed",
            consecutiveFailures = 0,
            testedAt = now.ToString("O"),
        });
    }

    [HttpPost("test-all")]
    public async Task<IActionResult> TestAll([FromBody] TestAllPayload? payload, CancellationToken ct)
    {
        var includeDisabled = payload?.IncludeDisabled ?? false;
        var platformFilter = NullIfBlank(payload?.PlatformType);

        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<SamSyncDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.TestAllConnectorsJsonAsync(CurrentActor(), includeDisabled, platformFilter, ct),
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
            var targets = store.Connections
                .Where(c => c.ArchivedAt == null && (includeDisabled || c.IsEnabled))
                .Where(c => platformFilter is null || string.Equals(c.PlatformType, platformFilter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.PlatformType)
                .ThenBy(c => c.ConnectionName)
                .ToList();

            var results = targets
                .Select(c => SimulateDemoTest(store, c, "ForceAll", CurrentActor(), now))
                .ToList();

            return Ok(new
            {
                total = results.Count,
                succeeded = results.Count(r => r.Succeeded),
                failed = results.Count(r => r.Status == "Failed"),
                blocked = results.Count(r => r.Status == "Blocked"),
                testedAt = now.ToString("O"),
                results,
            });
        }
    }

    [HttpPost("{id:guid}/reset-circuit")]
    public async Task<IActionResult> ResetCircuit(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Platform connection not found." });

                mem.ConsecutiveFailures = 0;
                mem.CircuitState = "Closed";
                mem.CircuitOpenedAt = null;
                mem.LastError = null;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionCircuitReset",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { displayName = mem.ConnectionName, circuitState = "Closed" }, JsonOptions),
                    OccurredAt = now,
                });

                var acctName = mem.AccountId.HasValue
                    ? store.Accounts.FirstOrDefault(a => a.Id == mem.AccountId.Value)?.Name
                    : null;
                return Ok(ToDto(mem, acctName));
            }
        }

        var entity = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Platform connection not found." });

        entity.ConsecutiveFailures = 0;
        entity.CircuitState = "Closed";
        entity.CircuitOpenedAt = null;
        entity.LastError = null;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionCircuitReset",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { displayName = entity.ConnectionName, circuitState = "Closed" }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var accountName = entity.AccountId.HasValue
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId.Value).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        return Ok(ToDto(entity, accountName));
    }

    [HttpGet("test-logs")]
    public async Task<IActionResult> ListTestLogs(
        [FromQuery] Guid? connectionId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? testMode = null,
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
                var connNames = store.Connections.ToDictionary(c => c.Id, c => c.ConnectionName);
                var query = store.ConnectorTestLogs.AsEnumerable();
                if (connectionId.HasValue) query = query.Where(l => l.ConnectionId == connectionId.Value);
                if (!string.IsNullOrWhiteSpace(status)) query = query.Where(l => string.Equals(l.Status, status.Trim(), StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(testMode)) query = query.Where(l => string.Equals(l.TestMode, testMode.Trim(), StringComparison.OrdinalIgnoreCase));

                var logs = query
                    .OrderByDescending(l => l.TestedAt)
                    .Take(take)
                    .Select(l => new
                    {
                        id = l.Id,
                        connectionId = l.ConnectionId,
                        connectionName = l.ConnectionId.HasValue && connNames.TryGetValue(l.ConnectionId.Value, out var n) ? n : null,
                        platformType = l.PlatformType,
                        testMode = l.TestMode,
                        status = l.Status,
                        httpStatusCode = l.HttpStatusCode,
                        latencyMs = l.LatencyMs,
                        message = l.Message,
                        triggeredBy = l.TriggeredBy,
                        testedAt = l.TestedAt.ToString("O"),
                    })
                    .ToList();

                return Ok(new { logs });
            }
        }

        var dbQuery = db.ConnectorTestLogs.AsNoTracking();
        if (connectionId.HasValue) dbQuery = dbQuery.Where(l => l.ConnectionId == connectionId.Value);
        if (!string.IsNullOrWhiteSpace(status)) dbQuery = dbQuery.Where(l => l.Status == status.Trim());
        if (!string.IsNullOrWhiteSpace(testMode)) dbQuery = dbQuery.Where(l => l.TestMode == testMode.Trim());

        var rows = await dbQuery
            .OrderByDescending(l => l.TestedAt)
            .Take(take)
            .ToListAsync(ct);

        var connIds = rows.Where(r => r.ConnectionId.HasValue).Select(r => r.ConnectionId!.Value).Distinct().ToList();
        var connLookup = connIds.Count > 0
            ? await db.PlatformConnections.AsNoTracking()
                .Where(c => connIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.ConnectionName, ct)
            : new Dictionary<Guid, string>();

        return Ok(new
        {
            logs = rows.Select(l => new
            {
                id = l.Id,
                connectionId = l.ConnectionId,
                connectionName = l.ConnectionId.HasValue && connLookup.TryGetValue(l.ConnectionId.Value, out var n) ? n : null,
                platformType = l.PlatformType,
                testMode = l.TestMode,
                status = l.Status,
                httpStatusCode = l.HttpStatusCode,
                latencyMs = l.LatencyMs,
                message = l.Message,
                triggeredBy = l.TriggeredBy,
                testedAt = l.TestedAt.ToString("O"),
            }).ToList()
        });
    }

    private sealed record DemoTestResponse(
        Guid ConnectionId,
        string PlatformType,
        string ConnectionName,
        string TestMode,
        bool Succeeded,
        string Status,
        int? HttpStatusCode,
        int LatencyMs,
        string Message,
        bool BlockedBySsrf,
        bool RateLimited,
        string CircuitState,
        int ConsecutiveFailures,
        string TestedAt);

    private static DemoTestResponse SimulateDemoTest(
        AdminInMemoryStore store,
        SharedPlatformConnection conn,
        string testMode,
        string triggeredBy,
        DateTimeOffset now)
    {
        var message = $"Demo alive check succeeded for {conn.ConnectionName} ({conn.PlatformType}).";
        conn.LastTestedAt = now;
        conn.LastTestStatus = "Succeeded";
        conn.ConsecutiveFailures = 0;
        conn.CircuitState = "Closed";
        conn.CircuitOpenedAt = null;
        conn.LastError = null;
        conn.UpdatedAt = now;

        store.ConnectorTestLogs.Insert(0, new PlatformConnectorTestLog
        {
            Id = Guid.NewGuid(),
            ConnectionId = conn.Id,
            PlatformType = conn.PlatformType,
            TestMode = testMode,
            Status = "Succeeded",
            HttpStatusCode = 200,
            LatencyMs = 82,
            Message = message,
            TriggeredBy = triggeredBy,
            TestedAt = now,
        });

        return new DemoTestResponse(
            ConnectionId: conn.Id,
            PlatformType: conn.PlatformType,
            ConnectionName: conn.ConnectionName,
            TestMode: testMode,
            Succeeded: true,
            Status: "Succeeded",
            HttpStatusCode: 200,
            LatencyMs: 82,
            Message: message,
            BlockedBySsrf: false,
            RateLimited: false,
            CircuitState: conn.CircuitState,
            ConsecutiveFailures: conn.ConsecutiveFailures,
            TestedAt: now.ToString("O"));
    }
}
