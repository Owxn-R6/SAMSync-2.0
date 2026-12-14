using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Api.Auth;
using SamSyncOrbit.SharedData;

namespace Orbit.Api.Controllers;

public sealed record ConnectorDataQuery(
    Guid? ConnectionId,
    string? PlatformType,
    string? DatasetKey,
    Guid? AccountId,
    string? ExternalId,
    string? Search,
    int Limit,
    int Offset);

public sealed record ConnectorDataPageResult(
    int Total,
    int Limit,
    int Offset,
    IReadOnlyList<object> Items);

public interface IConnectorDataQueryService
{
    Task<ConnectorDataPageResult> QueryAsync(ConnectorDataQuery query, CancellationToken ct = default);
}

public sealed class DemoConnectorDataQueryService : IConnectorDataQueryService
{
    public Task<ConnectorDataPageResult> QueryAsync(ConnectorDataQuery query, CancellationToken ct = default)
        => Task.FromResult(new ConnectorDataPageResult(0, query.Limit, query.Offset, Array.Empty<object>()));
}

public sealed class PostgresConnectorDataQueryService(PlatformDbContext db) : IConnectorDataQueryService
{
    public async Task<ConnectorDataPageResult> QueryAsync(ConnectorDataQuery query, CancellationToken ct = default)
    {
        var q = db.ConnectorRecords
            .AsNoTracking()
            .Where(r => r.ArchivedAt == null);

        if (query.ConnectionId.HasValue)
        {
            q = q.Where(r => r.ConnectionId == query.ConnectionId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.PlatformType))
        {
            var pt = query.PlatformType.Trim().ToLowerInvariant();
            q = q.Where(r => r.PlatformType.ToLower() == pt);
        }

        if (!string.IsNullOrWhiteSpace(query.DatasetKey))
        {
            var dk = query.DatasetKey.Trim().ToLowerInvariant();
            q = q.Where(r => r.DatasetKey.ToLower() == dk);
        }

        if (query.AccountId.HasValue)
        {
            q = q.Where(r => r.AccountId == query.AccountId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.ExternalId))
        {
            var ext = query.ExternalId.Trim();
            q = q.Where(r => r.ExternalId == ext);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(r =>
                r.ExternalId.ToLower().Contains(term) ||
                r.PlatformType.ToLower().Contains(term) ||
                r.DatasetKey.ToLower().Contains(term) ||
                (r.CanonicalEntityTable != null && r.CanonicalEntityTable.ToLower().Contains(term)));
        }

        var total = await q.CountAsync(ct);
        var rows = await q
            .OrderByDescending(r => r.SyncedAt)
            .ThenBy(r => r.ExternalId)
            .Skip(query.Offset)
            .Take(query.Limit)
            .ToListAsync(ct);

        var items = rows.Select(r => (object)new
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

        return new ConnectorDataPageResult(total, query.Limit, query.Offset, items);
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

[ApiController]
[Route("api/connector-data")]
[Authorize(Policy = OrbitPolicies.AnyAuthenticated)]
public sealed class ConnectorDataController(IConnectorDataQueryService queryService) : ControllerBase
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

        var result = await queryService.QueryAsync(
            new ConnectorDataQuery(connectionId, platformType, datasetKey, accountId, externalId, search, safeLimit, safeOffset),
            ct);

        return Ok(new
        {
            total = result.Total,
            limit = result.Limit,
            offset = result.Offset,
            items = result.Items
        });
    }
}
