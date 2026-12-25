using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/connector-data")]
[Authorize(Policy = AuthorizationPolicies.ConnectorDataRead)]
public sealed class ConnectorDataController(IServiceProvider services) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] Guid? connectionId,
        [FromQuery] string? platformType,
        [FromQuery] string? datasetKey,
        [FromQuery] Guid? accountId,
        [FromQuery] string? externalId,
        [FromQuery] string? search,
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken ct = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 200);
        var safeOffset = Math.Max(0, offset);

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new
            {
                total = 0,
                limit = safeLimit,
                offset = safeOffset,
                items = Array.Empty<object>()
            });
        }

        var query = db.ConnectorRecords
            .AsNoTracking()
            .Where(r => r.ArchivedAt == null);

        if (connectionId.HasValue)
        {
            query = query.Where(r => r.ConnectionId == connectionId.Value);
        }

        if (!string.IsNullOrWhiteSpace(platformType))
        {
            var pt = platformType.Trim().ToLowerInvariant();
            query = query.Where(r => r.PlatformType.ToLower() == pt);
        }

        if (!string.IsNullOrWhiteSpace(datasetKey))
        {
            var dk = datasetKey.Trim().ToLowerInvariant();
            query = query.Where(r => r.DatasetKey.ToLower() == dk);
        }

        if (accountId.HasValue)
        {
            query = query.Where(r => r.AccountId == accountId.Value);
        }

        if (!string.IsNullOrWhiteSpace(externalId))
        {
            var ext = externalId.Trim();
            query = query.Where(r => r.ExternalId == ext);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(r =>
                r.ExternalId.ToLower().Contains(term) ||
                r.PlatformType.ToLower().Contains(term) ||
                r.DatasetKey.ToLower().Contains(term) ||
                (r.CanonicalEntityTable != null && r.CanonicalEntityTable.ToLower().Contains(term)));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(r => r.SyncedAt)
            .ThenBy(r => r.ExternalId)
            .Skip(safeOffset)
            .Take(safeLimit)
            .ToListAsync(ct);

        var items = rows.Select(r => new
        {
            id = r.Id,
            connectionId = r.ConnectionId,
            datasetId = r.DatasetId,
            accountId = r.AccountId,
            platformType = r.PlatformType,
            datasetKey = r.DatasetKey,
            externalId = r.ExternalId,
            payloadSha256 = r.PayloadSha256,
            payload = TryParseJson(r.PayloadJson),
            payloadJson = r.PayloadJson,
            canonicalEntityTable = r.CanonicalEntityTable,
            canonicalEntityId = r.CanonicalEntityId,
            sourceUpdatedAt = r.SourceUpdatedAt?.ToString("O"),
            syncedAt = r.SyncedAt.ToString("O")
        }).ToList();

        return Ok(new
        {
            total,
            limit = safeLimit,
            offset = safeOffset,
            items
        });
    }

    private static JsonNode? TryParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonNode.Parse(json);
        }
        catch
        {
            return null;
        }
    }
}
