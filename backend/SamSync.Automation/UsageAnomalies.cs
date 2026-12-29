using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>
/// Issue #682: compares each customer's newest device and licence shortfall counts with that customer's own recent range, and tells the
/// account's owner (the Leads when it has none) once per unusual change. Statistics only, counts only. Nothing raises a case and
/// ORBIT's score is never touched. People acknowledge or snooze in ORBIT.
/// </summary>
public static class UsageAnomalies
{
    public const string JobKey = "usage.anomalies";
    public const string EventType = "samsync.usage.anomaly";
    public const string DevicesTotal = "devices_total", DevicesReporting = "devices_reporting", Shortfall = "licence_shortfall";

    public sealed record Reading(Guid AccountId, string Source, string Metric, DateOnly Date, int Value);
    public sealed record Range(int Usual, int Low, int High);

    /// <summary>The newest reading's recent range when it is unusual against it, else null. <paramref name="readings"/>: one series, oldest first.</summary>
    public static Range? Detect(IReadOnlyList<Reading> readings, HealthScoreSettings s)
    {
        var newest = readings[^1];
        var history = readings.Where(r => r.Date < newest.Date && r.Date >= newest.Date.AddDays(-s.AnomalyHistoryDays))
            .Select(r => r.Value).Order().ToList();
        if (history.Count < s.AnomalyMinReadings) return null;
        var mid = history.Count / 2;
        var usual = history.Count % 2 == 1 ? history[mid] : (int)Math.Round((history[mid - 1] + history[mid]) / 2.0);
        var range = new Range(usual, history[0], history[^1]);
        return Unusual(newest.Metric, newest.Value, range, s) ? range : null;
    }

    private static bool Unusual(string metric, int value, Range r, HealthScoreSettings s)
    {
        // A shortfall going down is good news, so only a rise counts
        var outside = value > r.High || (metric != Shortfall && value < r.Low);
        var change = Math.Abs((long)value - r.Usual);
        return outside && change >= s.AnomalyMinChange && change * 100 >= (long)s.AnomalyChangePercent * r.Usual;
    }

    public static string Says(string metric, string source, int value, int usual)
    {
        var what = metric switch { DevicesTotal => "Devices", DevicesReporting => "Reporting devices", _ => "Licences short" };
        var percent = usual == 0 ? "" : $", {Math.Round(Math.Abs(value - usual) * 100.0 / usual)}%";
        return $"{what} ({(source == "SnowSLM" ? "Snow License Manager" : "Snow Atlas")}) {(value > usual ? "rose" : "fell")} to {value:N0} from a usual {usual:N0} ({(value > usual ? "up" : "down")} {Math.Abs(value - usual):N0}{percent}).";
    }

    public static async Task<(object Summary, bool PublishedNotification)> RunAsync(SamSyncDbContext db, IMessageBus bus, DateOnly today, CancellationToken ct)
    {
        var s = HealthScoreSettings.Parse((await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(a => a.Key == HealthScoreSettings.Key, ct))?.Value);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.ArchivedAt == null && a.RetiredAt == null).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var series = (await ReadingsAsync(db, today.AddDays(-s.AnomalyHistoryDays - s.AnomalyFreshDays), s, today, ct))
            .Where(r => accounts.ContainsKey(r.AccountId))
            .GroupBy(r => (r.AccountId, r.Source, r.Metric));
        var open = (await db.UsageAnomalies.Where(a => a.EndedAt == null).ToListAsync(ct)).ToDictionary(a => (a.AccountId, a.Source, a.Metric));

        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var owners = (await db.AccountProfiles.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct))
            .Select(p => (p.AccountId, Owner: Escalations.OwnerOf(p, lookups, users).Id))
            .Where(x => x.Owner is Guid id && users.ContainsKey(id))
            .GroupBy(x => x.AccountId)
            .ToDictionary(g => g.Key, g => g.First().Owner!.Value);

        var found = 0;
        var ended = 0;
        var now = DateTimeOffset.UtcNow;
        foreach (var group in series)
        {
            var readings = group.OrderBy(r => r.Date).ToList();
            var newest = readings[^1];
            // An old reading says nothing about today, so it neither raises nor clears anything
            if (newest.Date < today.AddDays(-s.AnomalyFreshDays)) continue;

            if (open.TryGetValue(group.Key, out var a))
            {
                // Still outside the range it left, the same way. After a whole history window it's the new normal
                var still = Unusual(a.Metric, newest.Value, new Range(a.Usual, a.Low, a.High), s)
                    && (newest.Value > a.Usual) == (a.Value > a.Usual)
                    && today.DayNumber - a.DetectedOn.DayNumber < s.AnomalyHistoryDays;
                if (still) { a.Value = newest.Value; a.ReadingDate = newest.Date; }
                else { a.EndedAt = now; ended++; }
                a.UpdatedAt = now;
                continue;
            }

            if (Detect(readings, s) is not { } range) continue;
            var (accountId, source, metric) = group.Key;
            db.UsageAnomalies.Add(new SharedUsageAnomaly
            {
                Id = Guid.NewGuid(), AccountId = accountId, Source = source, Metric = metric, Value = newest.Value, Usual = range.Usual,
                Low = range.Low, High = range.High, ReadingDate = newest.Date, DetectedOn = today, UpdatedAt = now
            });
            found++;
            // Issue #28: publishing saves, so the alert and its notification are written together
            await bus.PublishAsync("samsync", EventType, new
            {
                recipientUserId = owners.TryGetValue(accountId, out var o) ? o : (Guid?)null,
                recipientRoles = new[] { "Lead" },
                channels = new[] { "in_app" },
                accountId,
                title = $"Unusual change: {accounts[accountId]}",
                message = $"{accounts[accountId]}: {Says(metric, source, newest.Value, range.Usual)}",
                deepLinkUrl = $"/accounts/{accountId}",
            }, ct: ct);
        }

        await db.SaveChangesAsync(ct);
        return (new { found, ended }, found > 0);
    }

    // Only good reads: a failed or partial one, or a connection that is failing now, is left out so it never looks like a fall
    private static async Task<List<Reading>> ReadingsAsync(SamSyncDbContext db, DateOnly from, HealthScoreSettings s, DateOnly today, CancellationToken ct)
    {
        var failing = (await db.PlatformConnections.AsNoTracking()
                .Where(c => !c.IsEnabled || c.ArchivedAt != null || c.ConsecutiveFailures > 0 || c.CircuitState != "Closed")
                .Select(c => c.Id).ToListAsync(ct))
            .ToHashSet();

        await using var orbit = OrbitDbContext.On(db);
        var metrics = (await orbit.AccountMetricsDaily.AsNoTracking()
                .Where(m => m.MetricDate >= from && m.MetricDate <= today && (m.SourcePlatform == "SnowAtlas" || m.SourcePlatform == "SnowSLM"))
                .ToListAsync(ct))
            .Where(m => !PartialRead(m.BreakdownJson))
            .ToList();
        var positions = await db.LicencePositions.AsNoTracking()
            .Where(p => p.SnapshotDate >= from && p.SnapshotDate <= today && p.Shortfall != null)
            .ToListAsync(ct);

        var readings = new List<Reading>();
        void Add(Guid account, string source, string metric, DateOnly date, int value, Guid? connection)
        {
            if (connection is { } c && failing.Contains(c) && date >= today.AddDays(-s.AnomalyFreshDays)) return;
            readings.Add(new(account, source, metric, date, value));
        }
        foreach (var m in metrics)
        {
            Add(m.AccountId, m.SourcePlatform, DevicesTotal, m.MetricDate, m.TotalDeviceCount, m.ConnectionId);
            Add(m.AccountId, m.SourcePlatform, DevicesReporting, m.MetricDate, m.ActiveDeviceCount, m.ConnectionId);
        }
        foreach (var g in positions.GroupBy(p => (p.AccountId, p.Source, p.SnapshotDate)))
            Add(g.Key.AccountId, g.Key.Source, Shortfall, g.Key.SnapshotDate, g.Sum(p => p.Shortfall!.Value), g.First().ConnectionId);
        return readings;
    }

    // Snow License Manager keeps a reading whose computer list failed or was cut short (errors: inventory, inventoryPartial)
    private static bool PartialRead(string? breakdownJson) => breakdownJson is not null
        && System.Text.Json.Nodes.JsonNode.Parse(breakdownJson) is System.Text.Json.Nodes.JsonObject o
        && o["errors"] is System.Text.Json.Nodes.JsonArray errors
        && errors.Any(e => e?.ToString().StartsWith("inventory", StringComparison.Ordinal) == true);
}
