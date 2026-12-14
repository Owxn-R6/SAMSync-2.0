using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/connections")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class ConnectionsController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly string[] ValidPlatformTypes =
        ["SnowAtlas", "SnowSLM", "Aternity", "ServiceNow", "MicrosoftGraph"];

    private static readonly string[] ValidAuthModes =
        ["OAuthClientCredentials", "BasicApiKey", "ManagedIdentity", "OBO"];

    public sealed record SaveConnectionPayload(
        Guid? AccountId,
        string PlatformType,
        string DisplayName,
        string BaseUrl,
        string? TenantOrSiteKey,
        string AuthMode,
        string? KeyVaultSecretRef,
        bool IsSpeShared = false,
        bool IsEnabled = true);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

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
        if (!TryValidate(payload, out var platformType, out var authMode, out var secretRef, out var err))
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
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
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
                    DiffJson = JsonSerializer.Serialize(new { entity.PlatformType, displayName = entity.ConnectionName, entity.BaseUrl }, JsonOptions),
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
            DiffJson = JsonSerializer.Serialize(new { entity.PlatformType, displayName = entity.ConnectionName, entity.BaseUrl, entity.AuthMode }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var accountName = entity.AccountId.HasValue
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId.Value).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        return Created($"/api/connections/{entity.Id}", ToDto(entity, accountName));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveConnectionPayload payload, CancellationToken ct)
    {
        if (!TryValidate(payload, out var platformType, out var authMode, out var secretRef, out var err))
        {
            return BadRequest(new { error = err });
        }

        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.Connections.FirstOrDefault(c => c.Id == id);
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
                mem.UpdatedAt = now;

                var acctName = mem.AccountId.HasValue
                    ? store.Accounts.FirstOrDefault(a => a.Id == mem.AccountId.Value)?.Name
                    : null;
                return Ok(ToDto(mem, acctName));
            }
        }

        var entity = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound(new { error = "Platform connection not found." });

        entity.AccountId = payload.AccountId;
        entity.PlatformType = platformType;
        entity.ConnectionName = payload.DisplayName.Trim();
        entity.BaseUrl = payload.BaseUrl.Trim();
        entity.TenantOrSiteKey = NullIfBlank(payload.TenantOrSiteKey);
        entity.AuthMode = authMode;
        entity.KeyVaultSecretRef = secretRef;
        entity.IsSpeShared = payload.IsSpeShared;
        entity.IsEnabled = payload.IsEnabled;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PlatformConnectionUpdated",
            EntitySchema = "shared",
            EntityTable = "platform_connections",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.PlatformType, displayName = entity.ConnectionName, entity.IsEnabled }, JsonOptions),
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
                var mem = store.Connections.FirstOrDefault(c => c.Id == id);
                if (mem is null) return NotFound(new { error = "Platform connection not found." });
                mem.IsEnabled = !mem.IsEnabled;
                mem.UpdatedAt = now;
                return Ok(new { id = mem.Id, isEnabled = mem.IsEnabled });
            }
        }

        var entity = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == id, ct);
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
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var removed = store.Connections.RemoveAll(c => c.Id == id) > 0;
                return removed ? Ok(new { removed = true, id }) : NotFound(new { error = "Platform connection not found." });
            }
        }

        var entity = await db.PlatformConnections.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound(new { error = "Platform connection not found." });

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
        return Ok(new { removed = true, id });
    }

    private static bool TryValidate(
        SaveConnectionPayload payload,
        out string platformType,
        out string authMode,
        out string? secretRef,
        out string? error)
    {
        platformType = string.Empty;
        authMode = string.Empty;
        secretRef = null;
        error = null;

        if (string.IsNullOrWhiteSpace(payload.DisplayName) || string.IsNullOrWhiteSpace(payload.BaseUrl))
        {
            error = "Display name and Base URL are required.";
            return false;
        }

        if (!Uri.TryCreate(payload.BaseUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            error = "Base URL must be a valid HTTP or HTTPS URL.";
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

        var matchedAuth = ValidAuthModes.FirstOrDefault(
            m => string.Equals(m, payload.AuthMode?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matchedAuth is null)
        {
            error = "Invalid authMode.";
            return false;
        }
        authMode = matchedAuth;

        secretRef = NullIfBlank(payload.KeyVaultSecretRef);
        if (secretRef is not null &&
            (secretRef.Any(char.IsWhiteSpace) || secretRef.Contains("://", StringComparison.Ordinal) || secretRef.Contains("=", StringComparison.Ordinal)))
        {
            error = "keyVaultSecretRef must be a secret reference name only (no spaces, URLs, or plaintext credentials).";
            return false;
        }

        return true;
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
            authMode = c.AuthMode,
            keyVaultSecretRef = c.KeyVaultSecretRef ?? string.Empty,
            isSpeShared = c.IsSpeShared,
            isEnabled = c.IsEnabled,
            lastTestedAt = c.LastTestedAt?.ToString("O"),
            lastTestStatus = c.LastTestStatus,
            createdAt = c.CreatedAt.ToString("O"),
            updatedAt = c.UpdatedAt.ToString("O"),
        };
}
