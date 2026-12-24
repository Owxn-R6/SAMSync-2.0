using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Services;

/// <summary>Works out each rule's per-account schedule and turns it into Planned events.</summary>
internal sealed class PostgresCalendarRulePlanner(PlatformDbContext db, PlatformDbContext ruleDb)
{
    public async Task<IReadOnlyList<CalendarRuleWithAccountsDto>> GetRulesAsync(CancellationToken ct = default)
    {
        var rules = await ruleDb.CalendarScheduleRules.AsNoTracking()
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);

        var profiles = await db.AccountProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.AccountId, ct);

        var renewalsByAcc = (await db.AccountRenewals.AsNoTracking()
                .Where(r => r.ArchivedAt == null)
                .ToListAsync(ct))
            .GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.EndDate, x.IsExpired)).ToList());

        var settings = await db.CalendarRuleAccountSettings.AsNoTracking().ToListAsync(ct);
        var events = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.RuleId != null)
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = new List<CalendarRuleWithAccountsDto>(rules.Count);

        foreach (var rule in rules)
        {
            var ruleSettings = settings.Where(s => s.RuleId == rule.Id).ToDictionary(s => s.AccountId);
            var ruleEvents = events.Where(e => e.RuleId == rule.Id).GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.ToList());

            var accDtos = new List<CalendarRuleAccountSettingDto>(accounts.Count);
            foreach (var acc in accounts)
            {
                profiles.TryGetValue(acc.Id, out var prof);
                ruleSettings.TryGetValue(acc.Id, out var setting);
                renewalsByAcc.TryGetValue(acc.Id, out var accRenewals);
                ruleEvents.TryGetValue(acc.Id, out var accEvents);

                var (anchor, kind) = CalendarScheduleCalculator.ResolveAnchorDate(
                    rule.AnchorSource,
                    setting?.CustomAnchorDate,
                    prof?.NextRenewalDate,
                    accRenewals ?? [],
                    today);

                DateOnly? nextScheduled = accEvents?
                    .Where(e => e.ScheduledDate >= today && (e.Status == "Planned" || e.Status == "Confirmed"))
                    .OrderBy(e => e.ScheduledDate)
                    .Select(e => (DateOnly?)e.ScheduledDate)
                    .FirstOrDefault();

                if (nextScheduled is null && anchor is DateOnly aDate && !(setting?.IsOmitted ?? false))
                {
                    var preview = CalendarScheduleCalculator.ComputeOccurrenceDates(
                        aDate,
                        setting?.CustomAnchorDate.HasValue ?? false,
                        rule.OffsetDays,
                        setting?.StaggerOffsetDays ?? 0,
                        rule.CadenceType,
                        rule.CustomIntervalDays,
                        today,
                        today.AddMonths(rule.HorizonMonths));
                    nextScheduled = preview.Count > 0 ? preview[0].Date : null;
                }

                accDtos.Add(new CalendarRuleAccountSettingDto
                {
                    AccountId = acc.Id.ToString(),
                    AccountName = acc.Name,
                    CustomerType = prof?.CustomerType ?? "Platform",
                    IsOmitted = setting?.IsOmitted ?? false,
                    CustomAnchorDate = setting?.CustomAnchorDate?.ToString("yyyy-MM-dd"),
                    StaggerOffsetDays = setting?.StaggerOffsetDays ?? 0,
                    SourceAnchorDate = anchor?.ToString("yyyy-MM-dd"),
                    SourceAnchorKind = kind,
                    NextScheduledDate = nextScheduled?.ToString("yyyy-MM-dd"),
                    MissingAnchor = anchor is null && !(setting?.IsOmitted ?? false),
                    PlannedCount = accEvents?.Count(e => e.Status == "Planned" || e.Status == "Confirmed") ?? 0
                });
            }

            result.Add(new CalendarRuleWithAccountsDto
            {
                Rule = ToRuleDto(rule),
                Accounts = accDtos
            });
        }

        return result;
    }

    public async Task<CalendarSyncResultDto?> SyncRuleEventsAsync(Guid ruleId, string actorEmail, CancellationToken ct = default)
    {
        var rule = await ruleDb.CalendarScheduleRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (rule is null) return null;

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var windowStart = today.AddDays(-30);
        var windowEnd = today.AddMonths(rule.HorizonMonths);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .ToListAsync(ct);
        var profiles = await db.AccountProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.AccountId, ct);
        var renewalsByAcc = (await db.AccountRenewals.AsNoTracking()
                .Where(r => r.ArchivedAt == null)
                .ToListAsync(ct))
            .GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.EndDate, x.IsExpired)).ToList());

        var settings = await db.CalendarRuleAccountSettings.AsNoTracking()
            .Where(s => s.RuleId == ruleId)
            .ToDictionaryAsync(s => s.AccountId, ct);

        var existingEvents = await db.CalendarEvents
            .Where(e => e.RuleId == ruleId)
            .ToListAsync(ct);

        if (!rule.IsActive)
        {
            var plannedToRemove = existingEvents.Where(e => e.Status == "Planned").ToList();
            db.CalendarEvents.RemoveRange(plannedToRemove);
            await db.SaveChangesAsync(ct);
            return new CalendarSyncResultDto
            {
                RuleId = rule.Id.ToString(),
                GeneratedCount = 0,
                ActiveAccountsCount = 0,
                OmittedAccountsCount = settings.Values.Count(s => s.IsOmitted),
                MissingAnchorCount = 0
            };
        }

        var generatedCount = 0;
        var activeCount = 0;
        var omittedCount = 0;
        var missingAnchorCount = 0;

        foreach (var acc in accounts)
        {
            settings.TryGetValue(acc.Id, out var setting);
            var accEvents = existingEvents.Where(e => e.AccountId == acc.Id).ToList();

            if (setting?.IsOmitted == true)
            {
                omittedCount++;
                db.CalendarEvents.RemoveRange(accEvents.Where(e => e.Status == "Planned"));
                continue;
            }

            profiles.TryGetValue(acc.Id, out var prof);
            renewalsByAcc.TryGetValue(acc.Id, out var accRenewals);

            var (anchor, _) = CalendarScheduleCalculator.ResolveAnchorDate(
                rule.AnchorSource,
                setting?.CustomAnchorDate,
                prof?.NextRenewalDate,
                accRenewals ?? [],
                today);

            // Always rebuild future unconfirmed Planned occurrences cleanly
            var replaced = accEvents.Where(e => e.Status == "Planned").ToList();
            db.CalendarEvents.RemoveRange(replaced);

            if (anchor is not DateOnly anchorDate)
            {
                missingAnchorCount++;
                continue;
            }

            activeCount++;
            var kept = accEvents.Where(e => e.Status != "Planned").Select(e => e.ScheduledDate).ToList();

            var occurrences = CalendarScheduleCalculator.ComputeOccurrenceDates(
                anchorDate,
                setting?.CustomAnchorDate.HasValue ?? false,
                rule.OffsetDays,
                setting?.StaggerOffsetDays ?? 0,
                rule.CadenceType,
                rule.CustomIntervalDays,
                windowStart,
                windowEnd);

            foreach (var (occIndex, date) in occurrences)
            {
                if (CalendarScheduleCalculator.IsAlreadyThere(date, kept, rule.CadenceType, rule.CustomIntervalDays)) continue;
                // KEEP IN STEP: InMemoryCalendarService. Counting back never invents a missed meeting: one before today stays only if it was planned already
                if (occIndex < 0 && date < today && !replaced.Any(e => e.ScheduledDate == date)) continue;

                db.CalendarEvents.Add(new SamCalendarEvent
                {
                    Id = Guid.NewGuid(),
                    RuleId = rule.Id,
                    AccountId = acc.Id,
                    Title = CalendarScheduleCalculator.BuildEventTitle(rule.Name, acc.Name),
                    EventType = rule.EventType,
                    ScheduledDate = date,
                    OccurrenceIndex = occIndex,
                    Status = "Planned",
                    IsDateOverridden = setting?.CustomAnchorDate.HasValue ?? false,
                    Notes = rule.Description,
                    CreatedAt = now,
                    UpdatedAt = now,
                    CreatedByUserId = actor?.Id,
                    UpdatedByUserId = actor?.Id
                });
                generatedCount++;
            }
        }

        CalendarAudit.Add(db, actor, "CalendarRuleSynced", "calendar_schedule_rules", rule.Id, new { generatedCount, activeCount, omittedCount, missingAnchorCount }, now);

        await db.SaveChangesAsync(ct);

        return new CalendarSyncResultDto
        {
            RuleId = rule.Id.ToString(),
            GeneratedCount = generatedCount,
            ActiveAccountsCount = activeCount,
            OmittedAccountsCount = omittedCount,
            MissingAnchorCount = missingAnchorCount
        };
    }

    private static CalendarScheduleRuleDto ToRuleDto(SamCalendarScheduleRule r) => new()
    {
        Id = r.Id.ToString(),
        Name = r.Name,
        EventType = r.EventType,
        CadenceType = r.CadenceType,
        CustomIntervalDays = r.CustomIntervalDays,
        AnchorSource = r.AnchorSource,
        OffsetDays = r.OffsetDays,
        HorizonMonths = r.HorizonMonths,
        Description = r.Description,
        IsActive = r.IsActive,
        CreatedAt = r.CreatedAt.ToString("O"),
        UpdatedAt = r.UpdatedAt.ToString("O")
    };
}
