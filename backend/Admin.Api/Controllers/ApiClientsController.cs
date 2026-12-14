using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/api-clients")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class ApiClientsController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record SaveApiClientPayload(
        string Name,
        string? Description,
        Dictionary<string, string>? Permissions,
        bool IsActive = true,
        string? ExpiresAt = null);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentAdminEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? "admin@samsync";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(new
                {
                    clients = store.ApiClients.OrderByDescending(c => c.CreatedAt).Select(ToSummary).ToList(),
                    resources = UnifiedApiPermissionCatalog.Resources,
                });
            }
        }

        var rows = await db.ApiClients.AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        return Ok(new
        {
            clients = rows.Select(ToSummary).ToList(),
            resources = UnifiedApiPermissionCatalog.Resources,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveApiClientPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "API instance name is required." });
        }

        if (!TryParseExpiry(payload.ExpiresAt, out var expiresAt, out var err))
        {
            return BadRequest(new { error = err });
        }

        var now = DateTimeOffset.UtcNow;
        var clientId = "sam_cli_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var plainSecret = "sam_sec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var secretPrefix = plainSecret[..14];
        var secretHash = PasswordHashing.HashPassword(plainSecret);
        var permissionsJson = UnifiedApiPermissionCatalog.SerializePermissions(payload.Permissions);

        var entity = new SharedApiClient
        {
            Id = Guid.NewGuid(),
            Name = payload.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim(),
            ClientId = clientId,
            SecretPrefix = secretPrefix,
            SecretHash = secretHash,
            PermissionsJson = permissionsJson,
            IsActive = payload.IsActive,
            ExpiresAt = expiresAt,
            CreatedByEmail = CurrentAdminEmail(),
            CreatedAt = now,
            UpdatedAt = now,
        };

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                store.ApiClients.Insert(0, entity);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ApiClientCreated",
                    EntitySchema = "shared",
                    EntityTable = "api_clients",
                    EntityId = entity.Id,
                    DiffJson = JsonSerializer.Serialize(new { entity.Name, entity.ClientId }, JsonOptions),
                    OccurredAt = now,
                });
            }
            return Created($"/api/api-clients/{entity.Id}", new { client = ToSummary(entity), clientId = entity.ClientId, clientSecret = plainSecret });
        }

        db.ApiClients.Add(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ApiClientCreated",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                name = entity.Name,
                clientId = entity.ClientId,
                permissions = UnifiedApiPermissionCatalog.DeserializePermissions(entity.PermissionsJson),
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Created($"/api/api-clients/{entity.Id}", new { client = ToSummary(entity), clientId = entity.ClientId, clientSecret = plainSecret });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveApiClientPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "API instance name is required." });
        }

        if (!TryParseExpiry(payload.ExpiresAt, out var expiresAt, out var err))
        {
            return BadRequest(new { error = err });
        }

        var now = DateTimeOffset.UtcNow;
        var permissionsJson = UnifiedApiPermissionCatalog.SerializePermissions(payload.Permissions);

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.ApiClients.FirstOrDefault(c => c.Id == id);
                if (mem is null) return NotFound(new { error = "API instance not found." });

                mem.Name = payload.Name.Trim();
                mem.Description = string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim();
                mem.PermissionsJson = permissionsJson;
                mem.IsActive = payload.IsActive;
                mem.ExpiresAt = expiresAt;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ApiClientUpdated",
                    EntitySchema = "shared",
                    EntityTable = "api_clients",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { mem.Name, mem.IsActive }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(ToSummary(mem));
            }
        }

        var entity = await db.ApiClients.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound(new { error = "API instance not found." });

        entity.Name = payload.Name.Trim();
        entity.Description = string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim();
        entity.PermissionsJson = permissionsJson;
        entity.IsActive = payload.IsActive;
        entity.ExpiresAt = expiresAt;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ApiClientUpdated",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                name = entity.Name,
                clientId = entity.ClientId,
                isActive = entity.IsActive,
                permissions = UnifiedApiPermissionCatalog.DeserializePermissions(entity.PermissionsJson),
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(ToSummary(entity));
    }

    [HttpPost("{id:guid}/rotate")]
    public async Task<IActionResult> RotateSecret(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var plainSecret = "sam_sec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var secretPrefix = plainSecret[..14];
        var secretHash = PasswordHashing.HashPassword(plainSecret);

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.ApiClients.FirstOrDefault(c => c.Id == id);
                if (mem is null) return NotFound(new { error = "API instance not found." });

                mem.SecretPrefix = secretPrefix;
                mem.SecretHash = secretHash;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ApiClientSecretRotated",
                    EntitySchema = "shared",
                    EntityTable = "api_clients",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { mem.Name, mem.ClientId, mem.SecretPrefix }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(new { client = ToSummary(mem), clientId = mem.ClientId, clientSecret = plainSecret });
            }
        }

        var entity = await db.ApiClients.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound(new { error = "API instance not found." });

        entity.SecretPrefix = secretPrefix;
        entity.SecretHash = secretHash;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ApiClientSecretRotated",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.Name, entity.ClientId, entity.SecretPrefix }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { client = ToSummary(entity), clientId = entity.ClientId, clientSecret = plainSecret });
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
                var removed = store.ApiClients.RemoveAll(c => c.Id == id) > 0;
                if (!removed) return NotFound(new { error = "API instance not found." });

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "ApiClientDeleted",
                    EntitySchema = "shared",
                    EntityTable = "api_clients",
                    EntityId = id,
                    DiffJson = JsonSerializer.Serialize(new { id }, JsonOptions),
                    OccurredAt = now,
                });
                return Ok(new { removed = true, id });
            }
        }

        var entity = await db.ApiClients.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound(new { error = "API instance not found." });

        db.ApiClients.Remove(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "ApiClientDeleted",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.Name, entity.ClientId }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { removed = true, id });
    }

    private static bool TryParseExpiry(string? raw, out DateTimeOffset? expiresAt, out string? error)
    {
        expiresAt = null;
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;

        if (!DateTimeOffset.TryParse(raw, out var parsed))
        {
            error = "Invalid expiresAt timestamp format.";
            return false;
        }

        expiresAt = parsed.ToUniversalTime();
        return true;
    }

    private static object ToSummary(SharedApiClient entity)
    {
        var perms = UnifiedApiPermissionCatalog.DeserializePermissions(entity.PermissionsJson);
        return new
        {
            id = entity.Id.ToString(),
            name = entity.Name,
            description = entity.Description ?? string.Empty,
            clientId = entity.ClientId,
            secretPrefix = entity.SecretPrefix,
            permissions = perms,
            scopes = UnifiedApiPermissionCatalog.ExpandScopes(perms).ToList(),
            isActive = entity.IsActive,
            expiresAt = entity.ExpiresAt?.ToString("O"),
            lastUsedAt = entity.LastUsedAt?.ToString("O"),
            lastUsedIp = entity.LastUsedIp,
            createdByEmail = entity.CreatedByEmail ?? string.Empty,
            createdAt = entity.CreatedAt.ToString("O"),
            updatedAt = entity.UpdatedAt.ToString("O"),
        };
    }
}
