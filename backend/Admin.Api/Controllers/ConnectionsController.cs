using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/connections")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed partial class ConnectionsController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly string[] ValidPlatformTypes =
        ["SnowAtlas", "SnowSLM", "Aternity", "ServiceNow", "MicrosoftGraph", "FlexeraOne", "CustomRest", "FlexeraDocs", "FlexeraCommunity", "FlexeraCCO", "Xensam", "Smtp", "NotificationWebhook", "AzureOpenAI"];

    private static readonly string[] ValidAuthModes =
        ["OAuthClientCredentials", "OAuthAuthorizationCode", "BasicApiKey", "BearerToken", "ManagedIdentity", "OBO", "None"];

    private static readonly string[] ValidDirections =
        ["Inbound", "Outbound", "Bidirectional"];

    [GeneratedRegex(@"^[0-9a-zA-Z-]{1,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidKeyVaultRefRegex();

    public sealed record SaveCredentialsPayload(
        string? ClientId = null,
        string? ClientSecret = null,
        string? ApiKey = null,
        string? Username = null,
        string? Password = null,
        string? BearerToken = null,
        string? TokenUrl = null,
        string? Scope = null,
        Dictionary<string, string>? CustomHeaders = null);

    public sealed record SaveConnectionPayload(
        Guid? AccountId,
        string PlatformType,
        string DisplayName,
        string BaseUrl,
        string? TenantOrSiteKey,
        string AuthMode,
        string? KeyVaultSecretRef,
        bool IsSpeShared = false,
        bool IsEnabled = true,
        int? RateLimitRpm = null,
        string? MetadataJson = null,
        SaveCredentialsPayload? Credentials = null);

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

    public sealed record SaveDatasetPayload(
        string DatasetKey,
        string? DisplayName = null,
        string? Direction = null,
        int PollingIntervalMinutes = 60,
        bool IsEnabled = true,
        List<string>? SelectedFields = null,
        string? FilterConfigJson = null);

    public sealed record UpdateDatasetPayload(
        string? DisplayName = null,
        int PollingIntervalMinutes = 60,
        bool IsEnabled = true,
        List<string>? SelectedFields = null,
        string? FilterConfigJson = null);

    public sealed record ProcessOutboundPayload(int BatchSize = 25);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentActor()
        => User.FindFirstValue(ClaimTypes.Email)
           ?? User.FindFirstValue(ClaimTypes.Name)
           ?? "admin";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var acctMap = store.Accounts.ToDictionary(a => a.Id, a => a.Name);
                var items = store.Connections
                    .Where(c => c.ArchivedAt == null)
                    .OrderBy(c => c.PlatformType)
                    .ThenBy(c => c.ConnectionName)
                    .Select(c => ToDto(c, c.AccountId.HasValue && acctMap.TryGetValue(c.AccountId.Value, out var name) ? name : null))
                    .ToList();
                return Ok(new
                {
                    connections = items,
                    accounts = store.Accounts.Select(a => new { id = a.Id, name = a.Name, code = a.SoftcatAcctCode }).ToList(),
                    platformTypes = ValidPlatformTypes,
                    authModes = ValidAuthModes,
                });
            }
        }

        var rows = await db.PlatformConnections.AsNoTracking()
            .Where(c => c.ArchivedAt == null)
            .OrderBy(c => c.PlatformType)
            .ThenBy(c => c.ConnectionName)
            .ToListAsync(ct);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.Name)
            .Select(a => new { id = a.Id, name = a.Name, code = a.SoftcatAcctCode })
            .ToListAsync(ct);

        var accountLookup = accounts.ToDictionary(a => a.id, a => a.name);

        return Ok(new
        {
            connections = rows.Select(c => ToDto(c, c.AccountId.HasValue && accountLookup.TryGetValue(c.AccountId.Value, out var n) ? n : null)).ToList(),
            accounts,
            platformTypes = ValidPlatformTypes,
            authModes = ValidAuthModes,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveConnectionPayload payload, CancellationToken ct)
    {
        if (!TryValidate(payload, out var platformType, out var authMode, out var secretRef, out var metadataJson, out var rateLimitRpm, out var err))
        {
            return BadRequest(new { error = err });
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = payload.AccountId,
            PlatformType = platformType,
            ConnectionName = payload.DisplayName.Trim(),
            BaseUrl = payload.BaseUrl.Trim(),
            TenantOrSiteKey = NullIfBlank(payload.TenantOrSiteKey),
            AuthMode = authMode,
            KeyVaultSecretRef = secretRef,
            IsSpeShared = payload.IsSpeShared,
            IsEnabled = payload.IsEnabled,
            RateLimitRpm = rateLimitRpm,
            MetadataJson = metadataJson,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };

        var hasNewCreds = TryBuildCredentials(payload.Credentials, out var creds);
        var secretStore = services.GetService<IConnectorSecretStore>();
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            if (hasNewCreds && secretStore is not null)
            {
                var meta = await secretStore.SaveAsync(entity.Id, entity.KeyVaultSecretRef, creds!, CurrentAdminId(), ct);
                ApplySecretMetadata(entity, meta, now);
            }

            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                store.Connections.Add(entity);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionCreated",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = entity.Id,
                    DiffJson = SerializeScrubbedDiff(new
                    {
                        entity.PlatformType,
                        displayName = entity.ConnectionName,
                        baseUrl = SecretScrubber.Scrub(entity.BaseUrl, CollectSecrets(creds)),
                        entity.AuthMode,
                        entity.HasCredentials,
                        entity.ClientIdDisplay,
                    }, CollectSecrets(creds)),
                    OccurredAt = now,
                });
                var acctName = entity.AccountId.HasValue
                    ? store.Accounts.FirstOrDefault(a => a.Id == entity.AccountId.Value)?.Name
                    : null;
                return Created($"/api/connections/{entity.Id}", ToDto(entity, acctName));
            }
        }

        if (entity.AccountId.HasValue && !await db.Accounts.AnyAsync(a => a.Id == entity.AccountId.Value, ct))
        {
            return BadRequest(new { error = "Referenced accountId was not found." });
        }

        db.PlatformConnections.Add(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionCreated",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = SerializeScrubbedDiff(new
            {
                entity.PlatformType,
                displayName = entity.ConnectionName,
                baseUrl = SecretScrubber.Scrub(entity.BaseUrl, CollectSecrets(creds)),
                entity.AuthMode,
                hasCredentials = hasNewCreds,
            }, CollectSecrets(creds)),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        if (hasNewCreds && secretStore is not null)
        {
            var meta = await secretStore.SaveAsync(entity.Id, entity.KeyVaultSecretRef, creds!, CurrentAdminId(), ct);
            ApplySecretMetadata(entity, meta, now);
            await db.SaveChangesAsync(ct);
        }

        var accountName = entity.AccountId.HasValue
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId.Value).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        return Created($"/api/connections/{entity.Id}", ToDto(entity, accountName));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveConnectionPayload payload, CancellationToken ct)
    {
        if (!TryValidate(payload, out var platformType, out var authMode, out var secretRef, out var metadataJson, out var rateLimitRpm, out var err))
        {
            return BadRequest(new { error = err });
        }

        var now = DateTimeOffset.UtcNow;
        var hasNewCreds = TryBuildCredentials(payload.Credentials, out var creds);
        var secretStore = services.GetService<IConnectorSecretStore>();
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            SharedPlatformConnection? mem;
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                mem = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Platform connection not found." });

                mem.AccountId = payload.AccountId;
                mem.PlatformType = platformType;
                mem.ConnectionName = payload.DisplayName.Trim();
                mem.BaseUrl = payload.BaseUrl.Trim();
                mem.TenantOrSiteKey = NullIfBlank(payload.TenantOrSiteKey);
                mem.AuthMode = authMode;
                mem.KeyVaultSecretRef = secretRef;
                mem.IsSpeShared = payload.IsSpeShared;
                mem.IsEnabled = payload.IsEnabled;
                if (payload.RateLimitRpm.HasValue) mem.RateLimitRpm = rateLimitRpm;
                if (payload.MetadataJson is not null) mem.MetadataJson = metadataJson;
                mem.UpdatedAt = now;
            }

            if (hasNewCreds && secretStore is not null)
            {
                var meta = await secretStore.SaveAsync(mem.Id, mem.KeyVaultSecretRef, creds!, CurrentAdminId(), ct);
                lock (store.SyncRoot)
                {
                    ApplySecretMetadata(mem, meta, now);
                }
            }

            lock (store.SyncRoot)
            {
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionUpdated",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = mem.Id,
                    DiffJson = SerializeScrubbedDiff(new
                    {
                        mem.PlatformType,
                        displayName = mem.ConnectionName,
                        baseUrl = SecretScrubber.Scrub(mem.BaseUrl, CollectSecrets(creds)),
                        mem.IsEnabled,
                        credentialsUpdated = hasNewCreds,
                    }, CollectSecrets(creds)),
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

        if (payload.AccountId.HasValue && !await db.Accounts.AnyAsync(a => a.Id == payload.AccountId.Value, ct))
        {
            return BadRequest(new { error = "Referenced accountId was not found." });
        }

        entity.AccountId = payload.AccountId;
        entity.PlatformType = platformType;
        entity.ConnectionName = payload.DisplayName.Trim();
        entity.BaseUrl = payload.BaseUrl.Trim();
        entity.TenantOrSiteKey = NullIfBlank(payload.TenantOrSiteKey);
        entity.AuthMode = authMode;
        entity.KeyVaultSecretRef = secretRef;
        entity.IsSpeShared = payload.IsSpeShared;
        entity.IsEnabled = payload.IsEnabled;
        if (payload.RateLimitRpm.HasValue) entity.RateLimitRpm = rateLimitRpm;
        if (payload.MetadataJson is not null) entity.MetadataJson = metadataJson;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        // Preserve existing stored credentials unless new non-empty credential fields are supplied.
        if (hasNewCreds && secretStore is not null)
        {
            var meta = await secretStore.SaveAsync(entity.Id, entity.KeyVaultSecretRef, creds!, CurrentAdminId(), ct);
            ApplySecretMetadata(entity, meta, now);
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionUpdated",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = SerializeScrubbedDiff(new
            {
                entity.PlatformType,
                displayName = entity.ConnectionName,
                baseUrl = SecretScrubber.Scrub(entity.BaseUrl, CollectSecrets(creds)),
                entity.IsEnabled,
                credentialsUpdated = hasNewCreds,
            }, CollectSecrets(creds)),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var accountName = entity.AccountId.HasValue
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId.Value).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        return Ok(ToDto(entity, accountName));
    }

    [HttpPut("{id:guid}/credentials")]
    public async Task<IActionResult> UpdateCredentials(Guid id, [FromBody] SaveCredentialsPayload? payload, CancellationToken ct)
    {
        if (!TryBuildCredentials(payload, out var creds) || creds is null)
        {
            return BadRequest(new { error = "At least one credential field is required." });
        }

        var secretStore = services.GetService<IConnectorSecretStore>();
        if (secretStore is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Credential vault store is not configured." });
        }

        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            SharedPlatformConnection? mem;
            lock (store.SyncRoot)
            {
                mem = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Platform connection not found." });
            }

            var meta = await secretStore.SaveAsync(mem.Id, mem.KeyVaultSecretRef, creds, CurrentAdminId(), ct);

            lock (store.SyncRoot)
            {
                ApplySecretMetadata(mem, meta, now);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionCredentialsUpdated",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new
                    {
                        hasCredentials = mem.HasCredentials,
                        clientIdDisplay = mem.ClientIdDisplay,
                        secretHint = mem.SecretHint,
                    }, JsonOptions),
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

        var dbMeta = await secretStore.SaveAsync(entity.Id, entity.KeyVaultSecretRef, creds, CurrentAdminId(), ct);
        ApplySecretMetadata(entity, dbMeta, now);
        entity.UpdatedByUserId = CurrentAdminId();

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionCredentialsUpdated",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                hasCredentials = entity.HasCredentials,
                clientIdDisplay = entity.ClientIdDisplay,
                secretHint = entity.SecretHint,
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var accountName = entity.AccountId.HasValue
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId.Value).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        return Ok(ToDto(entity, accountName));
    }

    [HttpDelete("{id:guid}/credentials")]
    public async Task<IActionResult> DeleteCredentials(Guid id, CancellationToken ct)
    {
        var secretStore = services.GetService<IConnectorSecretStore>();
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            SharedPlatformConnection? mem;
            lock (store.SyncRoot)
            {
                mem = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Platform connection not found." });
            }

            if (secretStore is not null)
            {
                await secretStore.DeleteAsync(mem.Id, mem.KeyVaultSecretRef, ct);
            }

            lock (store.SyncRoot)
            {
                mem.HasCredentials = false;
                mem.ClientIdDisplay = null;
                mem.SecretHint = null;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionCredentialsDeleted",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { hasCredentials = false }, JsonOptions),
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

        if (secretStore is not null)
        {
            await secretStore.DeleteAsync(entity.Id, entity.KeyVaultSecretRef, ct);
        }

        entity.HasCredentials = false;
        entity.ClientIdDisplay = null;
        entity.SecretHint = null;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionCredentialsDeleted",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { hasCredentials = false }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var accountName = entity.AccountId.HasValue
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId.Value).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        return Ok(ToDto(entity, accountName));
    }

    [HttpPost("{id:guid}/toggle")]
    public async Task<IActionResult> Toggle(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Platform connection not found." });
                mem.IsEnabled = !mem.IsEnabled;
                mem.UpdatedAt = now;
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionToggled",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { displayName = mem.ConnectionName, mem.IsEnabled }, JsonOptions),
                    OccurredAt = now,
                });
                return Ok(new { id = mem.Id, isEnabled = mem.IsEnabled });
            }
        }

        var entity = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Platform connection not found." });

        entity.IsEnabled = !entity.IsEnabled;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionToggled",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { displayName = entity.ConnectionName, entity.IsEnabled }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { id = entity.Id, isEnabled = entity.IsEnabled });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var secretStore = services.GetService<IConnectorSecretStore>();
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            SharedPlatformConnection? removedConn;
            lock (store.SyncRoot)
            {
                removedConn = store.Connections.FirstOrDefault(c => c.Id == id);
                if (removedConn is null) return NotFound(new { error = "Platform connection not found." });
                store.Connections.Remove(removedConn);
                store.ConnectionDatasets.RemoveAll(d => d.ConnectionId == id);
                store.ConnectorTestLogs.RemoveAll(l => l.ConnectionId == id);
                store.OutboundSyncJobs.RemoveAll(j => j.ConnectionId == id);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PlatformConnectionDeleted",
                    EntitySchema = "shared",
                    EntityTable = "platform_connections",
                    EntityId = id,
                    DiffJson = JsonSerializer.Serialize(new { removedConn.PlatformType, displayName = removedConn.ConnectionName }, JsonOptions),
                    OccurredAt = now,
                });
            }

            if (secretStore is not null)
            {
                await secretStore.DeleteAsync(id, removedConn.KeyVaultSecretRef, ct);
            }

            return Ok(new { removed = true, id });
        }

        var entity = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound(new { error = "Platform connection not found." });

        var secretRef = entity.KeyVaultSecretRef;
        db.PlatformConnections.Remove(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionDeleted",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.PlatformType, displayName = entity.ConnectionName }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        if (secretStore is not null)
        {
            try
            {
                await secretStore.DeleteAsync(id, secretRef, ct);
            }
            catch
            {
                // Best-effort cleanup for Key Vault when DB row is already deleted.
            }
        }

        return Ok(new { removed = true, id });
    }

    // =========================================================================
    // Force Test, Test Draft, Test All & Circuit Reset
    // =========================================================================

    [HttpPost("{id:guid}/test")]
    public async Task<IActionResult> TestConnection(Guid id, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();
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

    // =========================================================================
    // Catalog, Datasets & Polling
    // =========================================================================

    [HttpGet("catalog")]
    public IActionResult GetCatalog([FromQuery] string? platformType = null)
    {
        var items = string.IsNullOrWhiteSpace(platformType)
            ? ConnectorDatasetCatalog.All
            : ConnectorDatasetCatalog.GetForPlatform(platformType);

        return Ok(new { datasets = items });
    }

    [HttpGet("{id:guid}/datasets")]
    public async Task<IActionResult> ListDatasets(Guid id, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (!store.Connections.Any(c => c.Id == id && c.ArchivedAt == null))
                {
                    return NotFound(new { error = "Platform connection not found." });
                }

                var items = store.ConnectionDatasets
                    .Where(d => d.ConnectionId == id)
                    .OrderBy(d => d.DatasetKey)
                    .Select(ToDatasetDto)
                    .ToList();
                return Ok(new { datasets = items });
            }
        }

        if (!await db.PlatformConnections.AsNoTracking().AnyAsync(c => c.Id == id && c.ArchivedAt == null, ct))
        {
            return NotFound(new { error = "Platform connection not found." });
        }

        var rows = await db.ConnectionDatasets.AsNoTracking()
            .Where(d => d.ConnectionId == id)
            .OrderBy(d => d.DatasetKey)
            .ToListAsync(ct);

        return Ok(new { datasets = rows.Select(ToDatasetDto).ToList() });
    }

    [HttpPost("{id:guid}/datasets")]
    public async Task<IActionResult> CreateDataset(Guid id, [FromBody] SaveDatasetPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.DatasetKey))
        {
            return BadRequest(new { error = "datasetKey is required." });
        }

        if (payload.PollingIntervalMinutes < 1 || payload.PollingIntervalMinutes > 43_200)
        {
            return BadRequest(new { error = "pollingIntervalMinutes must be between 1 and 43200." });
        }

        if (!TryNormalizeJsonObject(payload.FilterConfigJson, out var filterConfigJson))
        {
            return BadRequest(new { error = "filterConfigJson must be a valid JSON object." });
        }

        var datasetKey = payload.DatasetKey.Trim();
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var conn = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
                if (conn is null) return NotFound(new { error = "Platform connection not found." });

                if (store.ConnectionDatasets.Any(d => d.ConnectionId == id && string.Equals(d.DatasetKey, datasetKey, StringComparison.OrdinalIgnoreCase)))
                {
                    return Conflict(new { error = $"Dataset '{datasetKey}' is already configured for this connection." });
                }

                var entity = BuildDatasetEntity(conn, datasetKey, payload, filterConfigJson, now, out var dirErr);
                if (dirErr is not null) return BadRequest(new { error = dirErr });

                store.ConnectionDatasets.Add(entity!);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ConnectionDatasetCreated",
                    EntitySchema = "shared",
                    EntityTable = "connection_datasets",
                    EntityId = entity!.Id,
                    DiffJson = JsonSerializer.Serialize(new { connectionId = id, entity.DatasetKey, entity.PollingIntervalMinutes }, JsonOptions),
                    OccurredAt = now,
                });

                return Created($"/api/connections/{id}/datasets/{entity.Id}", ToDatasetDto(entity));
            }
        }

        var dbConn = await db.PlatformConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null, ct);
        if (dbConn is null) return NotFound(new { error = "Platform connection not found." });

        var duplicate = await db.ConnectionDatasets.AnyAsync(
            d => d.ConnectionId == id && d.DatasetKey.ToLower() == datasetKey.ToLower(), ct);
        if (duplicate)
        {
            return Conflict(new { error = $"Dataset '{datasetKey}' is already configured for this connection." });
        }

        var dbEntity = BuildDatasetEntity(dbConn, datasetKey, payload, filterConfigJson, now, out var dbDirErr);
        if (dbDirErr is not null) return BadRequest(new { error = dbDirErr });

        db.ConnectionDatasets.Add(dbEntity!);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetCreated",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            EntityId = dbEntity!.Id,
            DiffJson = JsonSerializer.Serialize(new { connectionId = id, dbEntity.DatasetKey, dbEntity.PollingIntervalMinutes }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Created($"/api/connections/{id}/datasets/{dbEntity.Id}", ToDatasetDto(dbEntity));
    }

    [HttpPut("datasets/{datasetId:guid}")]
    public async Task<IActionResult> UpdateDataset(Guid datasetId, [FromBody] UpdateDatasetPayload payload, CancellationToken ct)
    {
        if (payload.PollingIntervalMinutes < 1 || payload.PollingIntervalMinutes > 43_200)
        {
            return BadRequest(new { error = "pollingIntervalMinutes must be between 1 and 43200." });
        }

        if (!TryNormalizeJsonObject(payload.FilterConfigJson, out var filterConfigJson))
        {
            return BadRequest(new { error = "filterConfigJson must be a valid JSON object." });
        }

        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == datasetId);
                if (ds is null) return NotFound(new { error = "Connection dataset not found." });

                var conn = store.Connections.FirstOrDefault(c => c.Id == ds.ConnectionId);
                var selected = ConnectorDatasetCatalog.ResolveSelectedFields(conn?.PlatformType, ds.DatasetKey, payload.SelectedFields);

                if (!string.IsNullOrWhiteSpace(payload.DisplayName)) ds.DisplayName = payload.DisplayName.Trim();
                ds.PollingIntervalMinutes = payload.PollingIntervalMinutes;
                ds.IsEnabled = payload.IsEnabled;
                if (payload.SelectedFields is not null)
                {
                    ds.SelectedFieldsJson = JsonSerializer.Serialize(selected, JsonOptions);
                }
                if (payload.FilterConfigJson is not null)
                {
                    ds.FilterConfigJson = filterConfigJson;
                }
                ds.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ConnectionDatasetUpdated",
                    EntitySchema = "shared",
                    EntityTable = "connection_datasets",
                    EntityId = ds.Id,
                    DiffJson = JsonSerializer.Serialize(new { ds.DatasetKey, ds.PollingIntervalMinutes, ds.IsEnabled }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(ToDatasetDto(ds));
            }
        }

        var entity = await db.ConnectionDatasets.FirstOrDefaultAsync(d => d.Id == datasetId, ct);
        if (entity is null) return NotFound(new { error = "Connection dataset not found." });

        var parentConn = await db.PlatformConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == entity.ConnectionId, ct);
        var resolvedFields = ConnectorDatasetCatalog.ResolveSelectedFields(parentConn?.PlatformType, entity.DatasetKey, payload.SelectedFields);

        if (!string.IsNullOrWhiteSpace(payload.DisplayName)) entity.DisplayName = payload.DisplayName.Trim();
        entity.PollingIntervalMinutes = payload.PollingIntervalMinutes;
        entity.IsEnabled = payload.IsEnabled;
        if (payload.SelectedFields is not null)
        {
            entity.SelectedFieldsJson = JsonSerializer.Serialize(resolvedFields, JsonOptions);
        }
        if (payload.FilterConfigJson is not null)
        {
            entity.FilterConfigJson = filterConfigJson;
        }
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetUpdated",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.DatasetKey, entity.PollingIntervalMinutes, entity.IsEnabled }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(ToDatasetDto(entity));
    }

    [HttpDelete("datasets/{datasetId:guid}")]
    public async Task<IActionResult> DeleteDataset(Guid datasetId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == datasetId);
                if (ds is null) return NotFound(new { error = "Connection dataset not found." });
                store.ConnectionDatasets.Remove(ds);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ConnectionDatasetDeleted",
                    EntitySchema = "shared",
                    EntityTable = "connection_datasets",
                    EntityId = datasetId,
                    DiffJson = JsonSerializer.Serialize(new { ds.ConnectionId, ds.DatasetKey }, JsonOptions),
                    OccurredAt = now,
                });
                return Ok(new { removed = true, id = datasetId });
            }
        }

        var entity = await db.ConnectionDatasets.FirstOrDefaultAsync(d => d.Id == datasetId, ct);
        if (entity is null) return NotFound(new { error = "Connection dataset not found." });

        db.ConnectionDatasets.Remove(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ConnectionDatasetDeleted",
            EntitySchema = "shared",
            EntityTable = "connection_datasets",
            EntityId = datasetId,
            DiffJson = JsonSerializer.Serialize(new { entity.ConnectionId, entity.DatasetKey }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { removed = true, id = datasetId });
    }

    [HttpPost("datasets/{datasetId:guid}/poll")]
    public async Task<IActionResult> PollDataset(Guid datasetId, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<PlatformDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.PollDatasetJsonAsync(datasetId, CurrentActor(), ct),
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
            var ds = store.ConnectionDatasets.FirstOrDefault(d => d.Id == datasetId);
            if (ds is null) return NotFound(new { error = "Connection dataset not found." });

            var conn = store.Connections.FirstOrDefault(c => c.Id == ds.ConnectionId && c.ArchivedAt == null);
            if (conn is null) return NotFound(new { error = "Platform connection not found." });

            return Ok(SimulateDemoDatasetPoll(conn, ds, now));
        }
    }

    [HttpPost("{id:guid}/poll")]
    public async Task<IActionResult> PollConnection(Guid id, CancellationToken ct)
    {
        var autoClient = services.GetRequiredService<AdminAutoEngineClient>();
        var db = services.GetService<PlatformDbContext>();

        if (autoClient.IsConfigured)
        {
            return await ProxyToAutoEngineAsync(
                () => autoClient.PollConnectionJsonAsync(id, CurrentActor(), ct),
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
            var conn = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null);
            if (conn is null) return NotFound(new { error = "Platform connection not found." });

            if (!conn.IsEnabled)
            {
                return Ok(new
                {
                    connectionId = conn.Id,
                    connectionName = conn.ConnectionName,
                    platformType = conn.PlatformType,
                    succeeded = false,
                    status = "Blocked",
                    circuitState = conn.CircuitState,
                    totalPolledRecords = 0,
                    insertedCount = 0,
                    updatedCount = 0,
                    unchangedCount = 0,
                    canonicalProjectedCount = 0,
                    unmappedAccountCount = 0,
                    skippedEchoCount = 0,
                    datasets = Array.Empty<object>(),
                    message = "Connection is disabled.",
                    polledAt = now.ToString("O"),
                });
            }

            var enabledDatasets = store.ConnectionDatasets
                .Where(d => d.ConnectionId == conn.Id && d.IsEnabled)
                .OrderBy(d => d.DatasetKey)
                .ToList();

            var datasetResults = enabledDatasets
                .Select(ds => SimulateDemoDatasetPoll(conn, ds, now))
                .ToList();

            return Ok(new
            {
                connectionId = conn.Id,
                connectionName = conn.ConnectionName,
                platformType = conn.PlatformType,
                succeeded = true,
                status = "Succeeded",
                circuitState = conn.CircuitState,
                totalPolledRecords = datasetResults.Sum(r => r.PolledCount),
                insertedCount = datasetResults.Sum(r => r.InsertedCount),
                updatedCount = datasetResults.Sum(r => r.UpdatedCount),
                unchangedCount = datasetResults.Sum(r => r.UnchangedCount),
                canonicalProjectedCount = datasetResults.Sum(r => r.CanonicalProjectedCount),
                unmappedAccountCount = 0,
                skippedEchoCount = 0,
                datasets = datasetResults,
                message = datasetResults.Count == 0
                    ? "No enabled datasets configured for this connection."
                    : $"Polled {datasetResults.Count} dataset(s) on '{conn.ConnectionName}' (demo mode).",
                polledAt = now.ToString("O"),
            });
        }
    }

    // =========================================================================
    // Test Logs & Outbound Sync Queue
    // =========================================================================

    [HttpGet("test-logs")]
    public async Task<IActionResult> ListTestLogs(
        [FromQuery] Guid? connectionId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? testMode = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, 200);
        var db = services.GetService<PlatformDbContext>();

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

    [HttpGet("outbound-jobs")]
    public async Task<IActionResult> ListOutboundJobs(
        [FromQuery] Guid? connectionId = null,
        [FromQuery] string? status = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, 200);
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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
        var db = services.GetService<PlatformDbContext>();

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

    // =========================================================================
    // Helpers
    // =========================================================================

    private IActionResult AutoEngineUnavailable()
        => StatusCode(StatusCodes.Status503ServiceUnavailable, new
        {
            error = "AUTO_ENGINE_URL is not configured. Live connector testing, polling, and outbound processing require SamSync.Automation."
        });

    private async Task<IActionResult> ProxyToAutoEngineAsync(Func<Task<string?>> call, string?[] knownSecrets)
    {
        try
        {
            var json = await call();
            return Content(string.IsNullOrWhiteSpace(json) ? "{}" : json, "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            var scrubbed = SecretScrubber.Scrub(ex.ResponseBody, knownSecrets);
            return StatusCode(ex.StatusCode, TryParseErrorBody(scrubbed));
        }
        catch (Exception ex)
        {
            var scrubbed = SecretScrubber.Scrub(ex.Message, knownSecrets);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = scrubbed });
        }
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

    private sealed record DemoDatasetPollResult(
        Guid DatasetId,
        Guid ConnectionId,
        string PlatformType,
        string DatasetKey,
        bool Succeeded,
        string Status,
        int? HttpStatusCode,
        int PolledCount,
        int InsertedCount,
        int UpdatedCount,
        int UnchangedCount,
        int CanonicalProjectedCount,
        int UnmappedAccountCount,
        int SkippedEchoCount,
        string? NextWatermark,
        string CircuitState,
        bool BlockedBySsrf,
        bool RateLimited,
        string Message,
        string PolledAt);

    private static DemoDatasetPollResult SimulateDemoDatasetPoll(
        SharedPlatformConnection conn,
        SharedConnectionDataset ds,
        DateTimeOffset now)
    {
        ds.LastPolledAt = now;
        ds.LastPollStatus = "Succeeded";
        ds.LastRecordCount = 5;
        ds.LastError = null;
        ds.LastWatermark = now.ToString("yyyy-MM-dd HH:mm:ss");
        ds.UpdatedAt = now;

        return new DemoDatasetPollResult(
            DatasetId: ds.Id,
            ConnectionId: conn.Id,
            PlatformType: conn.PlatformType,
            DatasetKey: ds.DatasetKey,
            Succeeded: true,
            Status: "Succeeded",
            HttpStatusCode: 200,
            PolledCount: 5,
            InsertedCount: 2,
            UpdatedCount: 1,
            UnchangedCount: 2,
            CanonicalProjectedCount: 3,
            UnmappedAccountCount: 0,
            SkippedEchoCount: 0,
            NextWatermark: ds.LastWatermark,
            CircuitState: conn.CircuitState,
            BlockedBySsrf: false,
            RateLimited: false,
            Message: $"Demo poll completed for {conn.PlatformType}/{ds.DatasetKey}.",
            PolledAt: now.ToString("O"));
    }

    private static SharedConnectionDataset? BuildDatasetEntity(
        SharedPlatformConnection conn,
        string datasetKey,
        SaveDatasetPayload payload,
        string filterConfigJson,
        DateTimeOffset now,
        out string? error)
    {
        error = null;
        var def = ConnectorDatasetCatalog.Find(conn.PlatformType, datasetKey);
        var direction = def?.Direction;
        // A two-way dataset (e.g. ServiceNow cases) is added read-only unless write-back is asked for by name,
        // so adding it to pull data can never start writing SAMSync's records into the other system.
        // KEEP IN STEP with readOnlyByDefault in admin-frontend/src/pages/connectionDirection.ts
        if (string.Equals(direction, "Bidirectional", StringComparison.OrdinalIgnoreCase))
        {
            direction = string.Equals(payload.Direction?.Trim(), "Bidirectional", StringComparison.OrdinalIgnoreCase)
                ? "Bidirectional"
                : "Inbound";
        }
        if (direction is null)
        {
            var rawDir = string.IsNullOrWhiteSpace(payload.Direction) ? "Inbound" : payload.Direction.Trim();
            direction = ValidDirections.FirstOrDefault(d => string.Equals(d, rawDir, StringComparison.OrdinalIgnoreCase));
            if (direction is null)
            {
                error = "direction must be Inbound, Outbound, or Bidirectional.";
                return null;
            }
        }

        var (targetSchema, targetTable) = ConnectorDatasetCatalog.ResolveTarget(conn.PlatformType, datasetKey);
        var selectedFields = ConnectorDatasetCatalog.ResolveSelectedFields(conn.PlatformType, datasetKey, payload.SelectedFields);

        return new SharedConnectionDataset
        {
            Id = Guid.NewGuid(),
            ConnectionId = conn.Id,
            DatasetKey = def?.DatasetKey ?? datasetKey,
            DisplayName = !string.IsNullOrWhiteSpace(payload.DisplayName)
                ? payload.DisplayName.Trim()
                : (def?.DisplayName ?? datasetKey),
            Direction = direction,
            TargetSchema = targetSchema,
            TargetTable = targetTable,
            PollingIntervalMinutes = payload.PollingIntervalMinutes,
            IsEnabled = payload.IsEnabled,
            SelectedFieldsJson = JsonSerializer.Serialize(selectedFields, JsonOptions),
            FilterConfigJson = filterConfigJson,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>
    /// A Snow Atlas connection names a region (never a free-typed address) and a tenant ID, the same rules ORBIT uses,
    /// so a customer's key can only be sent to Snow Atlas itself. See SnowAtlasRegions.
    /// </summary>
    // smtp is for email connections only, and email connections only take smtp (TryValidateOutboundService)
    private static bool IsAllowedScheme(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == "smtp";

    // Email, webhook and Azure OpenAI: what each needs, and nothing secret or risky in the plain address
    private static bool TryValidateOutboundService(
        string platformType, string baseUrl, string? tenant, SaveCredentialsPayload? credentials, out string? error)
    {
        var smtp = Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var address) && address.Scheme == "smtp";
        error = platformType switch
        {
            SmtpConnectorAdapter.Platform when !smtp => "The address must look like smtp://smtp.example.com:587.",
            not SmtpConnectorAdapter.Platform when smtp => "Base URL must be a valid HTTP or HTTPS URL.",
            SmtpConnectorAdapter.Platform when !System.Net.Mail.MailAddress.TryCreate(tenant?.Trim(), out _)
                => "Fill in the address emails are sent from.",
            // The full webhook address is a secret: only its host may be kept (and shown) as the connection's address
            NotificationWebhookConnectorAdapter.Platform when Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var u) && u.PathAndQuery != "/"
                => "Put the webhook address in its own secret box, not in the address.",
            NotificationWebhookConnectorAdapter.Platform when !string.IsNullOrWhiteSpace(credentials?.ApiKey)
                && !(Uri.TryCreate(credentials.ApiKey.Trim(), UriKind.Absolute, out var hook) && hook.Scheme == Uri.UriSchemeHttps)
                => "The webhook address must be an https URL.",
            AzureOpenAiConnectorAdapter.Platform when !AzureOpenAiConnectorAdapter.IsAllowedEndpoint(baseUrl)
                => "The address must be an Azure OpenAI endpoint (https://<name>.openai.azure.com).",
            AzureOpenAiConnectorAdapter.Platform when string.IsNullOrWhiteSpace(tenant)
                => "Fill in the deployment name.",
            _ => null,
        };
        return error is null;
    }

    private static bool TryValidateSnowAtlas(string platformType, string? baseUrl, string? tenant, out string? error)
    {
        error = null;
        if (!string.Equals(platformType, "SnowAtlas", StringComparison.Ordinal)) return true;
        if (!SnowAtlasRegions.IsAllowedBaseUrl(baseUrl))
        {
            error = "Snow Atlas connections must use a Snow Atlas region address (https://<region>.snowsoftware.io for " +
                    string.Join(", ", SnowAtlasRegions.Regions) + ", or the made-up Snow Atlas).";
            return false;
        }

        if (!SnowAtlasRegions.IsValidTenantId(tenant?.Trim()))
        {
            error = "Fill in the Snow Atlas tenant ID: 2 to 100 letters, digits, dots, dashes or underscores.";
            return false;
        }

        return true;
    }

    private static bool TryValidate(
        SaveConnectionPayload payload,
        out string platformType,
        out string authMode,
        out string? secretRef,
        out string metadataJson,
        out int rateLimitRpm,
        out string? error)
    {
        platformType = string.Empty;
        authMode = string.Empty;
        secretRef = null;
        metadataJson = "{}";
        rateLimitRpm = Math.Clamp(payload.RateLimitRpm ?? 60, 1, 6000);
        error = null;

        if (string.IsNullOrWhiteSpace(payload.DisplayName) || string.IsNullOrWhiteSpace(payload.BaseUrl))
        {
            error = "Display name and Base URL are required.";
            return false;
        }

        if (!Uri.TryCreate(payload.BaseUrl.Trim(), UriKind.Absolute, out var uri) ||
            !IsAllowedScheme(uri) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "Base URL must be a valid HTTP or HTTPS URL without embedded user credentials.";
            return false;
        }

        var matchedPlatform = ValidPlatformTypes.FirstOrDefault(
            t => string.Equals(t, payload.PlatformType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matchedPlatform is null)
        {
            error = "Invalid platformType.";
            return false;
        }
        platformType = matchedPlatform;

        if (!TryValidateOutboundService(matchedPlatform, payload.BaseUrl, payload.TenantOrSiteKey, payload.Credentials, out error))
        {
            return false;
        }

        if (!TryValidateSnowAtlas(matchedPlatform, payload.BaseUrl, payload.TenantOrSiteKey, out error))
        {
            return false;
        }

        var normalizedAuth = NormalizeAuthMode(payload.AuthMode);
        var matchedAuth = ValidAuthModes.FirstOrDefault(
            m => string.Equals(m, normalizedAuth, StringComparison.OrdinalIgnoreCase));
        if (matchedAuth is null)
        {
            error = "Invalid authMode.";
            return false;
        }
        authMode = matchedAuth;

        secretRef = NullIfBlank(payload.KeyVaultSecretRef);
        if (secretRef is not null && !ValidKeyVaultRefRegex().IsMatch(secretRef))
        {
            error = "keyVaultSecretRef must be 1–127 alphanumeric or hyphen characters (^[0-9a-zA-Z-]{1,127}$).";
            return false;
        }

        if (!TryNormalizeJsonObject(payload.MetadataJson, out metadataJson))
        {
            error = "metadataJson must be a valid JSON object.";
            return false;
        }

        return true;
    }

    private static string? NormalizeAuthMode(string? raw)
    {
        var trimmed = raw?.Trim();
        if (string.Equals(trimmed, "Basic", StringComparison.OrdinalIgnoreCase))
        {
            return "BasicApiKey";
        }
        return trimmed;
    }

    private static bool TryNormalizeJsonObject(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = "{}";
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw.Trim());
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                normalized = "{}";
                return false;
            }
            normalized = raw.Trim();
            return true;
        }
        catch
        {
            normalized = "{}";
            return false;
        }
    }

    private static bool TryBuildCredentials(SaveCredentialsPayload? payload, out ConnectorCredentials? credentials)
    {
        credentials = null;
        if (payload is null) return false;

        var clientId = NullIfBlank(payload.ClientId);
        var clientSecret = NullIfBlank(payload.ClientSecret);
        var apiKey = NullIfBlank(payload.ApiKey);
        var username = NullIfBlank(payload.Username);
        var password = NullIfBlank(payload.Password);
        var bearerToken = NullIfBlank(payload.BearerToken);
        var tokenUrl = NullIfBlank(payload.TokenUrl);
        var scope = NullIfBlank(payload.Scope);
        Dictionary<string, string>? customHeaders = null;

        if (payload.CustomHeaders is { Count: > 0 })
        {
            customHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in payload.CustomHeaders)
            {
                if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                {
                    customHeaders[k.Trim()] = v.Trim();
                }
            }
            if (customHeaders.Count == 0) customHeaders = null;
        }

        if (clientId is null && clientSecret is null && apiKey is null &&
            username is null && password is null && bearerToken is null &&
            tokenUrl is null && scope is null && customHeaders is null)
        {
            return false;
        }

        credentials = new ConnectorCredentials(
            ClientId: clientId,
            ClientSecret: clientSecret,
            ApiKey: apiKey,
            Username: username,
            Password: password,
            BearerToken: bearerToken,
            TokenUrl: tokenUrl,
            Scope: scope,
            CustomHeaders: customHeaders);
        return true;
    }

    private static void ApplySecretMetadata(SharedPlatformConnection entity, ConnectorSecretMetadata meta, DateTimeOffset now)
    {
        entity.HasCredentials = meta.HasCredentials;
        entity.ClientIdDisplay = meta.ClientIdDisplay;
        entity.SecretHint = meta.SecretHint;
        entity.UpdatedAt = now;
    }

    private static string SerializeScrubbedDiff(object diff, params string?[] knownSecrets)
        => SecretScrubber.Scrub(JsonSerializer.Serialize(diff, JsonOptions), knownSecrets);

    private static string?[] CollectSecrets(ConnectorCredentials? creds)
    {
        if (creds is null) return [];
        var list = new List<string?> { creds.ClientSecret, creds.ApiKey, creds.Password, creds.BearerToken };
        if (creds.CustomHeaders is not null)
        {
            list.AddRange(creds.CustomHeaders.Values);
        }
        return [.. list];
    }

    private static object TryParseErrorBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new { error = "Automation engine request failed." };
        try { return JsonSerializer.Deserialize<JsonElement>(body, JsonOptions); }
        catch { return new { error = body }; }
    }

    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static object ToDto(SharedPlatformConnection c, string? accountName)
        => new
        {
            id = c.Id,
            accountId = c.AccountId,
            accountName,
            platformType = c.PlatformType,
            displayName = c.ConnectionName,
            baseUrl = c.BaseUrl ?? string.Empty,
            tenantOrSiteKey = c.TenantOrSiteKey ?? string.Empty,
            authMode = string.Equals(c.AuthMode, "Basic", StringComparison.OrdinalIgnoreCase) ? "BasicApiKey" : c.AuthMode,
            keyVaultSecretRef = c.KeyVaultSecretRef ?? string.Empty,
            isSpeShared = c.IsSpeShared,
            isEnabled = c.IsEnabled,
            rateLimitRpm = c.RateLimitRpm,
            consecutiveFailures = c.ConsecutiveFailures,
            circuitState = c.CircuitState,
            circuitOpenedAt = c.CircuitOpenedAt?.ToString("O"),
            lastError = c.LastError,
            hasCredentials = c.HasCredentials,
            clientIdDisplay = c.ClientIdDisplay,
            secretHint = c.SecretHint,
            metadataJson = c.MetadataJson,
            lastTestedAt = c.LastTestedAt?.ToString("O"),
            lastTestStatus = c.LastTestStatus,
            createdAt = c.CreatedAt.ToString("O"),
            updatedAt = c.UpdatedAt.ToString("O"),
        };

    private static object ToDatasetDto(SharedConnectionDataset d)
    {
        List<string> selectedFields;
        try
        {
            selectedFields = JsonSerializer.Deserialize<List<string>>(d.SelectedFieldsJson, JsonOptions) ?? [];
        }
        catch
        {
            selectedFields = [];
        }

        return new
        {
            id = d.Id,
            connectionId = d.ConnectionId,
            datasetKey = d.DatasetKey,
            displayName = d.DisplayName,
            direction = d.Direction,
            targetSchema = d.TargetSchema,
            targetTable = d.TargetTable,
            pollingIntervalMinutes = d.PollingIntervalMinutes,
            isEnabled = d.IsEnabled,
            selectedFields,
            filterConfigJson = d.FilterConfigJson,
            lastWatermark = d.LastWatermark,
            lastPolledAt = d.LastPolledAt?.ToString("O"),
            lastPollStatus = d.LastPollStatus,
            lastRecordCount = d.LastRecordCount,
            lastError = d.LastError,
            createdAt = d.CreatedAt.ToString("O"),
            updatedAt = d.UpdatedAt.ToString("O"),
        };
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
