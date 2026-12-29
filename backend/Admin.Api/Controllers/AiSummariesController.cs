using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Issue #141: pause or limit AI case summaries, (#694) the daily AI spend limit, and (#682) the problem matching switch. Admins only; every change is audited.</summary>
[ApiController]
[Route("api/ai-summaries")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class AiSummariesController(IServiceProvider services) : ControllerBase
{
    public sealed record AiSummarySettingsPayload(string Mode, int DailyLimit, decimal? SpendLimitGbp = null, bool? ProblemMatching = null);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return Ok(new { available = false });
        var settings = await db.AppSettings.AsNoTracking()
            .Where(s => s.Key == AiSummaries.ModeKey || s.Key == AiSummaries.DailyLimitKey)
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var now = DateTimeOffset.UtcNow;
        var today = LondonClock.StartOfDay(now);
        return Ok(new
        {
            available = true,
            mode = settings.GetValueOrDefault(AiSummaries.ModeKey, "off"),
            dailyLimit = int.TryParse(settings.GetValueOrDefault(AiSummaries.DailyLimitKey), out var l) ? l : 0,
            usedToday = await db.AuditLogs.CountAsync(a => a.Action == AiSummaries.AuditAction && a.OccurredAt >= today, ct),
            summaries = await db.CaseSummaries.CountAsync(s => s.SummaryJson != null, ct),
            spendLimitGbp = await AiSpend.LimitAsync(db, ct),
            spentTodayGbp = await AiSpend.SpentTodayAsync(db, now, ct),
            problemMatching = await AiMatching.IsOnAsync(db, ct),
        });
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] AiSummarySettingsPayload payload, CancellationToken ct)
    {
        var mode = payload.Mode?.Trim().ToLowerInvariant();
        if (!AiSummaries.Modes.Contains(mode)) return BadRequest(new { error = "Mode must be off, manual or automatic." });
        if (payload.DailyLimit is < 0 or > 1000) return BadRequest(new { error = "The daily limit must be between 0 and 1000." });
        if (payload.SpendLimitGbp is { } spend && (spend < 0 || spend > AiSpend.MaxLimitGbp || decimal.Round(spend, 2) != spend))
            return BadRequest(new { error = "The daily spend limit must be between £0 and £1000, in pounds and pence." });
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return Conflict(new { error = "AI summaries need the PostgreSQL database." });

        var actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        var now = DateTimeOffset.UtcNow;
        var before = new Dictionary<string, string?>();
        var changes = new List<(string Key, string Value)> { (AiSummaries.ModeKey, mode!), (AiSummaries.DailyLimitKey, payload.DailyLimit.ToString()) };
        if (payload.SpendLimitGbp is { } newSpend) changes.Add((AiSpend.LimitKey, newSpend.ToString(CultureInfo.InvariantCulture)));
        if (payload.ProblemMatching is { } matching) changes.Add((AiMatching.SwitchKey, matching ? "true" : "false"));
        foreach (var (key, value) in changes)
        {
            var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
            before[key] = row?.Value;
            if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = key });
            row.Value = value;
            row.UpdatedAt = now;
            row.UpdatedByUserId = actorId;
        }
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = "AiSummarySettingsChanged",
            EntitySchema = "shared",
            EntityTable = "app_settings",
            DiffJson = JsonSerializer.Serialize(new { from = before, to = new { mode, payload.DailyLimit, payload.SpendLimitGbp, payload.ProblemMatching } }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { mode, dailyLimit = payload.DailyLimit, spendLimitGbp = await AiSpend.LimitAsync(db, ct), problemMatching = await AiMatching.IsOnAsync(db, ct) });
    }
}
