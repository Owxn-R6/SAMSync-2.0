using System.Text.Json;
using System.Text.RegularExpressions;
using Admin.Api.Auth;
using Admin.Api.Data;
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
public sealed partial class ConnectionsController(IServiceProvider services) : ConnectionsControllerBase
{
    [GeneratedRegex(@"^[0-9a-zA-Z-]{1,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidKeyVaultRefRegex();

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
        SaveCredentialsPayload? Credentials = null,
        bool CreateDefaultDatasets = false);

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
                var memDefaults = payload.CreateDefaultDatasets
                    ? ConnectionDatasetsController.BuildDefaultDatasets(entity, store.ConnectionDatasets
                        .Where(d => store.Connections.Any(c => c.Id == d.ConnectionId && c.ArchivedAt == null
                            && c.PlatformType == entity.PlatformType && c.AccountId == entity.AccountId))
                        .Select(d => d.DatasetKey), now)
                    : default;
                store.Connections.Add(entity);
                foreach (var d in memDefaults.Created ?? [])
                {
                    store.ConnectionDatasets.Add(d);
                    store.AuditLogs.Insert(0, ConnectionDatasetsController.DefaultDatasetCreatedAudit(d, CurrentAdminId(), now));
                }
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
                return Created($"/api/connections/{entity.Id}", WithDefaults(ToDto(entity, acctName), memDefaults));
            }
        }

        if (entity.AccountId.HasValue && !await db.Accounts.AnyAsync(a => a.Id == entity.AccountId.Value, ct))
        {
            return BadRequest(new { error = "Referenced accountId was not found." });
        }

        var defaults = payload.CreateDefaultDatasets
            ? ConnectionDatasetsController.BuildDefaultDatasets(entity, await db.ConnectionDatasets.AsNoTracking()
                .Where(d => db.PlatformConnections.Any(c => c.Id == d.ConnectionId && c.ArchivedAt == null
                    && c.PlatformType == entity.PlatformType && c.AccountId == entity.AccountId))
                .Select(d => d.DatasetKey)
                .ToListAsync(ct), now)
            : default;
        // One SaveChanges below, so the connection and its data sets are saved together or not at all
        db.ConnectionDatasets.AddRange(defaults.Created ?? []);
        db.AuditLogs.AddRange((defaults.Created ?? []).Select(d => ConnectionDatasetsController.DefaultDatasetCreatedAudit(d, CurrentAdminId(), now)));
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
        return Created($"/api/connections/{entity.Id}", WithDefaults(ToDto(entity, accountName), defaults));
    }

    // The new connection, plus which default data sets were made or skipped when they were asked for
    private static object WithDefaults(object dto, (List<SharedConnectionDataset>? Created, List<string>? Skipped) defaults)
    {
        if (defaults.Created is null) return dto;
        var node = JsonSerializer.SerializeToNode(dto, JsonOptions)!.AsObject();
        node["defaultDatasets"] = JsonSerializer.SerializeToNode(new
        {
            created = defaults.Created.Select(d => d.DatasetKey),
            skipped = defaults.Skipped,
        }, JsonOptions);
        return node;
    }

    public sealed record CreateCustomerPayload(string? Name, string? ServiceNowAccountId);

    /// <summary>
    /// Issue #402: a new customer from the connection form. Always live, like everything in this console. Same rules and
    /// audit as SAMSync's account create (name required, AccountCreated), and it refuses a second customer with the same
    /// name or ServiceNow account ID, answering with that customer so the form can pick it instead.
    /// </summary>
    [HttpPost("customers")]
    public async Task<IActionResult> CreateCustomer([FromBody] CreateCustomerPayload payload, CancellationToken ct)
    {
        var name = payload.Name?.Trim();
        var snId = NullIfBlank(payload.ServiceNowAccountId);
        if (string.IsNullOrEmpty(name)) return BadRequest(new { error = "Account name is required." });
        if (name.Length > 200 || snId?.Length > 100)
            return BadRequest(new { error = "The name must be 200 characters or fewer, the ServiceNow account ID 100 or fewer." });

        var now = DateTimeOffset.UtcNow;
        var entity = new SharedAccount
        {
            Id = Guid.NewGuid(),
            Name = name,
            ServicenowAccountId = snId,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };
        var audit = new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "AccountCreated",
            EntitySchema = "shared",
            EntityTable = "accounts",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { name, servicenowAccountId = snId }, JsonOptions),
            OccurredAt = now,
        };
        var lower = name.ToLowerInvariant();
        var created = new { id = entity.Id, name, code = (string?)null };

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var same = store.Accounts.FirstOrDefault(a => a.Name.Trim().ToLowerInvariant() == lower || (snId != null && a.ServicenowAccountId == snId));
                if (same is not null) return CustomerExists(same.Id, same.Name, same.SoftcatAcctCode, same.ServicenowAccountId == snId && snId != null);
                store.Accounts.Add(new DemoAccountSummary(entity.Id, name, null, snId));
                store.AuditLogs.Insert(0, audit);
                return Created($"/api/connections/customers/{entity.Id}", created);
            }
        }

        var existing = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && (a.Name.Trim().ToLower() == lower || (snId != null && a.ServicenowAccountId == snId)))
            .Select(a => new { a.Id, a.Name, a.SoftcatAcctCode, a.ServicenowAccountId })
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
            return CustomerExists(existing.Id, existing.Name, existing.SoftcatAcctCode, snId != null && existing.ServicenowAccountId == snId);

        db.Accounts.Add(entity);
        db.AuditLogs.Add(audit);
        await db.SaveChangesAsync(ct);
        return Created($"/api/connections/customers/{entity.Id}", created);
    }

    private ConflictObjectResult CustomerExists(Guid id, string name, string? code, bool sameServiceNowId)
        => Conflict(new
        {
            error = sameServiceNowId
                ? $"\"{name}\" already has that ServiceNow account ID."
                : $"A customer called \"{name}\" already exists.",
            account = new { id, name, code },
        });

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

        if (payload.AccountId is null && NeedsCustomer(matchedPlatform, payload.IsSpeShared))
        {
            error = "Pick the customer this connection belongs to.";
            return false;
        }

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

    // KEEP IN STEP with perCustomer in admin-frontend/src/pages/vendors.ts. An SLM ticked as SPE is shared by several customers.
    private static readonly string[] CustomerOnlyPlatformTypes = ["SnowAtlas", "Xensam", "FlexeraOne", "FlexeraCCO", "SnowSLM"];

    private static bool NeedsCustomer(string platformType, bool isSpeShared)
        => CustomerOnlyPlatformTypes.Contains(platformType) && !(platformType == "SnowSLM" && isSpeShared);

    private static void ApplySecretMetadata(SharedPlatformConnection entity, ConnectorSecretMetadata meta, DateTimeOffset now)
    {
        entity.HasCredentials = meta.HasCredentials;
        entity.ClientIdDisplay = meta.ClientIdDisplay;
        entity.SecretHint = meta.SecretHint;
        entity.UpdatedAt = now;
    }

    private static string SerializeScrubbedDiff(object diff, params string?[] knownSecrets)
        => SecretScrubber.Scrub(JsonSerializer.Serialize(diff, JsonOptions), knownSecrets);
}
