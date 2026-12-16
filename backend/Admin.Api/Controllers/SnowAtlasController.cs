using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// The admin console's Snow Atlas page (ORBIT's Sources page, moved here): every customer's Snow Atlas connection,
/// with its latest technical health and score history. Connections themselves are created, tested and read through
/// api/connections, which sends them to the automation engine. This controller only reads what that saved.
/// Never returns a key: credentials stay in the secret store.
/// </summary>
[ApiController]
[Route("api/snow-atlas")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class SnowAtlasController(IServiceProvider services) : ControllerBase
{
    private const int HistoryDays = 90;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var names = store.Accounts.ToDictionary(a => a.Id, a => a.Name);
                var rows = store.Connections
                    .Where(c => c.ArchivedAt == null && c.PlatformType == "SnowAtlas")
                    .OrderBy(c => c.ConnectionName)
                    .Select(c => ToDto(
                        c,
                        c.AccountId is Guid id && names.TryGetValue(id, out var n) ? n : null,
                        store.ConnectionDatasets.FirstOrDefault(d => d.ConnectionId == c.Id && d.DatasetKey == SnowAtlasDatasets.TechnicalHealth),
                        latest: null,
                        history: []))
                    .ToList();
                return Ok(Envelope(rows));
            }
        }

        var connections = await db.PlatformConnections.AsNoTracking()
            .Where(c => c.ArchivedAt == null && c.PlatformType == "SnowAtlas")
            .OrderBy(c => c.ConnectionName)
            .ToListAsync(ct);
        var ids = connections.Select(c => c.Id).ToList();
        var accountIds = connections.Where(c => c.AccountId.HasValue).Select(c => c.AccountId!.Value).Distinct().ToList();

        var accountNames = await db.Accounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Name })
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        var datasets = await db.ConnectionDatasets.AsNoTracking()
            .Where(d => ids.Contains(d.ConnectionId) && d.DatasetKey == SnowAtlasDatasets.TechnicalHealth)
            .ToListAsync(ct);

        // The newest check for each connection. Postgres picks it with DISTINCT ON, so only one row per connection comes back
        var latest = await db.OrbitPlatformChecks
            .FromSqlRaw(
                "SELECT DISTINCT ON (connection_id) * FROM orbit.platform_checks " +
                "WHERE source_platform = 'SnowAtlas' AND connection_id IS NOT NULL ORDER BY connection_id, checked_at DESC")
            .AsNoTracking()
            .ToListAsync(ct);
        var latestByConnection = latest.Where(c => ids.Contains(c.ConnectionId!.Value)).ToDictionary(c => c.ConnectionId!.Value);

        var since = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-HistoryDays));
        var history = await db.OrbitAccountMetricsDaily.AsNoTracking()
            .Where(m => m.SourcePlatform == "SnowAtlas" && m.ConnectionId != null && ids.Contains(m.ConnectionId.Value) && m.MetricDate >= since)
            .OrderBy(m => m.MetricDate)
            .Select(m => new { ConnectionId = m.ConnectionId!.Value, m.MetricDate, m.TechHealthScore })
            .ToListAsync(ct);
        var historyByConnection = history.GroupBy(h => h.ConnectionId).ToDictionary(
            g => g.Key,
            g => g.Select(h => new HistoryPoint(h.MetricDate.ToString("yyyy-MM-dd"), h.TechHealthScore is decimal s ? (int)Math.Round(s) : null)).ToList());

        var dtos = connections.Select(c => ToDto(
                c,
                c.AccountId is Guid id && accountNames.TryGetValue(id, out var n) ? n : null,
                datasets.FirstOrDefault(d => d.ConnectionId == c.Id),
                latestByConnection.GetValueOrDefault(c.Id),
                historyByConnection.GetValueOrDefault(c.Id) ?? []))
            .ToList();
        return Ok(Envelope(dtos));
    }

    private static object Envelope(IReadOnlyList<SnowAtlasCustomerDto> customers) => new
    {
        customers,
        regions = SnowAtlasRegions.Regions,
        demoRegion = SnowAtlasRegions.DemoRegion,
        datasetKey = SnowAtlasDatasets.TechnicalHealth,
    };

    public sealed record HistoryPoint(string Date, int? Score);

    public sealed record DatasetDto(Guid Id, bool IsEnabled, int PollingIntervalMinutes, DateTimeOffset? LastPolledAt, string? LastPollStatus, string? LastError);

    public sealed record HealthDto(Guid CheckId, DateTimeOffset CheckedAt, string Status, JsonElement Summary);

    public sealed record SnowAtlasCustomerDto(
        Guid ConnectionId,
        string ConnectionName,
        Guid? AccountId,
        string? AccountName,
        string? Region,
        string? TenantId,
        bool IsEnabled,
        bool HasCredentials,
        string? ClientIdDisplay,
        string? LastTestStatus,
        DateTimeOffset? LastTestedAt,
        string? LastError,
        int TargetPct,
        int ReportingDays,
        DatasetDto? Dataset,
        HealthDto? Health,
        IReadOnlyList<HistoryPoint> History);

    private static SnowAtlasCustomerDto ToDto(
        SharedPlatformConnection c,
        string? accountName,
        SharedConnectionDataset? dataset,
        OrbitPlatformCheck? latest,
        IReadOnlyList<HistoryPoint> history)
    {
        var (target, days) = ReadSettings(c.MetadataJson);
        return new SnowAtlasCustomerDto(
            c.Id,
            c.ConnectionName,
            c.AccountId,
            accountName,
            SnowAtlasRegions.TryGetRegion(c.BaseUrl, out var region) ? region : null,
            c.TenantOrSiteKey,
            c.IsEnabled,
            c.HasCredentials,
            c.ClientIdDisplay,
            c.LastTestStatus,
            c.LastTestedAt,
            c.LastError,
            target,
            days,
            dataset is null ? null : new DatasetDto(dataset.Id, dataset.IsEnabled, dataset.PollingIntervalMinutes, dataset.LastPolledAt, dataset.LastPollStatus, dataset.LastError),
            latest is null ? null : new HealthDto(latest.Id, latest.CheckedAt, latest.Status, ParseOrEmpty(latest.SummaryJson)),
            history);
    }

    // KEEP IN STEP: SnowAtlasConnectionSettings in backend/SamSyncOrbit.SnowAtlas (the automation engine scores with that one)
    private static (int TargetPct, int ReportingDays) ReadSettings(string? metadataJson)
    {
        int target = 70, days = 7;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(metadataJson) ? "{}" : metadataJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("targetPct", out var t) && t.TryGetInt32(out var tv) && tv is >= 1 and <= 100) target = tv;
                if (doc.RootElement.TryGetProperty("reportingDays", out var d) && d.TryGetInt32(out var dv) && dv is 7 or 14 or 30) days = dv;
            }
        }
        catch (JsonException)
        {
        }

        return (target, days);
    }

    private static JsonElement ParseOrEmpty(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var empty = JsonDocument.Parse("{}");
            return empty.RootElement.Clone();
        }
    }
}
