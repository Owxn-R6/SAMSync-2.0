#nullable enable
using System;
using System.Text.Json;

namespace SamSyncOrbit.SnowAtlasHealth;

/// <summary>
/// A Snow Atlas connection's own scoring settings, kept in shared.platform_connections.metadata_json:
/// { "targetPct": 70, "reportingDays": 7 }. Missing or odd values fall back to ORBIT's standard: 70% of devices reporting within 7 days.
/// KEEP IN STEP: WINDOWS in orbit/web/northstar/teams/sam-technical/technical-health.js and REPORTING_DAYS in admin-frontend/src/pages/snowAtlas.ts.
/// </summary>
public sealed record SnowAtlasConnectionSettings(int TargetPct, int ReportingDays)
{
    public const int DefaultTargetPct = 70;
    public const int DefaultReportingDays = 7;
    public static readonly int[] AllowedReportingDays = [7, 14, 30];

    public static SnowAtlasConnectionSettings Read(string? metadataJson)
    {
        int target = DefaultTargetPct, days = DefaultReportingDays;
        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(metadataJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("targetPct", out var t) && t.TryGetInt32(out var tv) && tv is >= 1 and <= 100) target = tv;
                    if (doc.RootElement.TryGetProperty("reportingDays", out var d) && d.TryGetInt32(out var dv) && Array.IndexOf(AllowedReportingDays, dv) >= 0) days = dv;
                }
            }
            catch (JsonException)
            {
            }
        }

        return new SnowAtlasConnectionSettings(target, days);
    }
}
