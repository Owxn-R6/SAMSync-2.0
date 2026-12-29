using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #694: one daily spend limit over every AI feature, per London day. Every AI call asks <see cref="IsPausedAsync"/> first
/// and writes its audit row with "costGbp"; the day's spend is the sum of those rows. A new AI feature adds its audit action to
/// <see cref="AuditActions"/>.
/// </summary>
public static class AiSpend
{
    public const string LimitKey = "ai_daily_spend_limit_gbp";
    public const decimal DefaultLimitGbp = 5m;
    public const decimal MaxLimitGbp = 1000m;
    public const string PausedMessage = "AI paused until tomorrow (daily limit reached)";

    private static readonly string[] AuditActions = [AiSummaries.AuditAction, AiMatching.AuditAction];

    public static async Task<decimal> LimitAsync(SamSyncDbContext db, CancellationToken ct = default)
    {
        var value = await db.AppSettings.AsNoTracking().Where(s => s.Key == LimitKey).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var limit) ? limit : DefaultLimitGbp;
    }

    public static async Task<decimal> SpentTodayAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct = default)
    {
        var start = LondonClock.StartOfDay(now);
        var rows = await db.AuditLogs.AsNoTracking()
            .Where(a => AuditActions.Contains(a.Action) && a.OccurredAt >= start)
            .Select(a => a.DiffJson)
            .ToListAsync(ct);
        return rows.Sum(Cost);
    }

    /// <summary>True once today's spend has reached the limit. The call that crosses it still runs, so a day can end just over.</summary>
    public static async Task<bool> IsPausedAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct = default)
        => await SpentTodayAsync(db, now, ct) >= await LimitAsync(db, ct);

    private static decimal Cost(string? diffJson)
    {
        if (string.IsNullOrEmpty(diffJson)) return 0;
        using var doc = JsonDocument.Parse(diffJson);
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("costGbp", out var c)
            && c.ValueKind == JsonValueKind.Number ? c.GetDecimal() : 0;
    }
}
