using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/api-clients")]
[Authorize(Policy = AuthorizationPolicies.UsersManage)]
public sealed class ApiClientsController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private Guid? CurrentAdminUserId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentAdminEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? "admin@samsync";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<InMemoryStore>();
            return Ok(new
            {
                clients = store.ApiClients
                    .OrderByDescending(c => c.CreatedAt)
                    .Select(ToSummary)
                    .ToList(),
                resources = ApiPermissionCatalog.Resources
            });
        }

        var rows = await db.ApiClients.AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        return Ok(new
        {
            clients = rows.Select(ToSummary).ToList(),
            resources = ApiPermissionCatalog.Resources
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveApiClientPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "API instance name is required." });
        }

        DateTimeOffset? expiresAt = null;
        if (!string.IsNullOrWhiteSpace(payload.ExpiresAt))
        {
            if (!DateTimeOffset.TryParse(payload.ExpiresAt, out var parsedExp))
            {
                return BadRequest(new { error = "Invalid expiresAt timestamp format." });
            }
            expiresAt = parsedExp.ToUniversalTime();
        }

        var now = DateTimeOffset.UtcNow;
        var clientId = ApiClientAuthService.GenerateClientId();
        var plainSecret = ApiClientAuthService.GenerateClientSecret();
        var secretPrefix = ApiClientAuthService.GetSecretPrefix(plainSecret);
        var secretHash = PasswordHashing.HashPassword(plainSecret);
        var permissionsJson = ApiPermissionCatalog.SerializePermissions(payload.Permissions);
        var actorEmail = CurrentAdminEmail();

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
            CreatedByEmail = actorEmail,
            CreatedAt = now,
            UpdatedAt = now
        };

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<InMemoryStore>();
            store.ApiClients.Insert(0, entity);
        }
        else
        {
            db.ApiClients.Add(entity);
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = CurrentAdminUserId(),
                SourceApp = "samsync",
                Action = "ApiClientCreated",
                EntitySchema = "shared",
                EntityTable = "api_clients",
                EntityId = entity.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    name = entity.Name,
                    clientId = entity.ClientId,
                    permissions = ApiPermissionCatalog.DeserializePermissions(entity.PermissionsJson)
                }, JsonOptions),
                OccurredAt = now
            });
            await db.SaveChangesAsync(ct);
        }

        var summary = ToSummary(entity);
        return Created($"/api/api-clients/{entity.Id}", new ApiClientSecretResult(summary, entity.ClientId, plainSecret));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveApiClientPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "API instance name is required." });
        }

        DateTimeOffset? expiresAt = null;
        if (!string.IsNullOrWhiteSpace(payload.ExpiresAt))
        {
            if (!DateTimeOffset.TryParse(payload.ExpiresAt, out var parsedExp))
            {
                return BadRequest(new { error = "Invalid expiresAt timestamp format." });
            }
            expiresAt = parsedExp.ToUniversalTime();
        }

        var now = DateTimeOffset.UtcNow;
        var permissionsJson = ApiPermissionCatalog.SerializePermissions(payload.Permissions);

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<InMemoryStore>();
            var mem = store.ApiClients.FirstOrDefault(c => c.Id == id);
            if (mem is null) return NotFound(new { error = "API instance not found." });

            mem.Name = payload.Name.Trim();
            mem.Description = string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim();
            mem.PermissionsJson = permissionsJson;
            mem.IsActive = payload.IsActive;
            mem.ExpiresAt = expiresAt;
            mem.UpdatedAt = now;
            return Ok(ToSummary(mem));
        }

        var entity = await db.ApiClients.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null)
        {
            return NotFound(new { error = "API instance not found." });
        }

        entity.Name = payload.Name.Trim();
        entity.Description = string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim();
        entity.PermissionsJson = permissionsJson;
        entity.IsActive = payload.IsActive;
        entity.ExpiresAt = expiresAt;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminUserId(),
            SourceApp = "samsync",
            Action = "ApiClientUpdated",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                name = entity.Name,
                clientId = entity.ClientId,
                isActive = entity.IsActive,
                permissions = ApiPermissionCatalog.DeserializePermissions(entity.PermissionsJson)
            }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return Ok(ToSummary(entity));
    }

    [HttpPost("{id:guid}/rotate")]
    public async Task<IActionResult> RotateSecret(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var plainSecret = ApiClientAuthService.GenerateClientSecret();
        var secretPrefix = ApiClientAuthService.GetSecretPrefix(plainSecret);
        var secretHash = PasswordHashing.HashPassword(plainSecret);

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<InMemoryStore>();
            var mem = store.ApiClients.FirstOrDefault(c => c.Id == id);
            if (mem is null) return NotFound(new { error = "API instance not found." });

            mem.SecretPrefix = secretPrefix;
            mem.SecretHash = secretHash;
            mem.UpdatedAt = now;
            return Ok(new ApiClientSecretResult(ToSummary(mem), mem.ClientId, plainSecret));
        }

        var entity = await db.ApiClients.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null)
        {
            return NotFound(new { error = "API instance not found." });
        }

        entity.SecretPrefix = secretPrefix;
        entity.SecretHash = secretHash;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminUserId(),
            SourceApp = "samsync",
            Action = "ApiClientSecretRotated",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                name = entity.Name,
                clientId = entity.ClientId,
                secretPrefix = entity.SecretPrefix
            }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return Ok(new ApiClientSecretResult(ToSummary(entity), entity.ClientId, plainSecret));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<InMemoryStore>();
            var removed = store.ApiClients.RemoveAll(c => c.Id == id) > 0;
            return removed ? Ok(new { removed = true, id }) : NotFound(new { error = "API instance not found." });
        }

        var entity = await db.ApiClients.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null)
        {
            return NotFound(new { error = "API instance not found." });
        }

        db.ApiClients.Remove(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminUserId(),
            SourceApp = "samsync",
            Action = "ApiClientDeleted",
            EntitySchema = "shared",
            EntityTable = "api_clients",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                name = entity.Name,
                clientId = entity.ClientId
            }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { removed = true, id });
    }

    private static ApiClientSummary ToSummary(SharedApiClient entity)
    {
        var perms = ApiPermissionCatalog.DeserializePermissions(entity.PermissionsJson);
        return new ApiClientSummary(
            Id: entity.Id.ToString(),
            Name: entity.Name,
            Description: entity.Description ?? string.Empty,
            ClientId: entity.ClientId,
            SecretPrefix: entity.SecretPrefix,
            Permissions: perms,
            Scopes: ApiPermissionCatalog.ExpandScopes(perms).ToList(),
            IsActive: entity.IsActive,
            ExpiresAt: entity.ExpiresAt?.ToString("O"),
            LastUsedAt: entity.LastUsedAt?.ToString("O"),
            LastUsedIp: entity.LastUsedIp,
            CreatedByEmail: entity.CreatedByEmail ?? string.Empty,
            CreatedAt: entity.CreatedAt.ToString("O"),
            UpdatedAt: entity.UpdatedAt.ToString("O"));
    }
}
