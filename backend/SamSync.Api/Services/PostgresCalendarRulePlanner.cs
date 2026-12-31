using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Services;

/// <summary>Works out each rule's per-account schedule and turns it into Planned events.</summary>
internal sealed class PostgresCalendarRulePlanner(SamSyncDbContext db, SamSyncDbContext ruleDb)
{
    public async Task<IReadOnlyList<CalendarRuleWithAccountsDto>> GetRulesAsync(CancellationToken ct = default)
    {
        var rules = await ruleDb.CalendarScheduleRules.AsNoTracking()
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);

        var profiles = await db.AccountProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.AccountId, ct);

        var renewalsByAcc = (await db.AccountRenewals.AsNoTracking()
                .Where(r => r.ArchivedAt == null)
                .ToListAsync(ct))
            .GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var agreed = await db.AccountPlans.AsNoTracking().Where(p => p.QbrCadenceMonths != null).ToDictionaryAsync(p => p.AccountId, p => p.QbrCadenceMonths, ct);

        var settings = await db.CalendarRuleAccountSettings.AsNoTracking().ToListAsync(ct);
        var events = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.RuleId != null && e.ArchivedAt == null)
            .ToListAsync(ct);

        var today = LondonClock.Today();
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

                var plan = PlanFor(rule, setting, prof, accRenewals ?? [], services, agreed.GetValueOrDefault(acc.Id), today);
                var (anchor, kind) = (plan.Anchor, plan.Kind);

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
                        plan.OffsetDays,
                        setting?.StaggerOffsetDays ?? 0,
                        plan.CadenceType,
                        plan.Interval,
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
                    MissingAnchor = anchor is null && !plan.NoReviews && !(setting?.IsOmitted ?? false),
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

    private readonly record struct Plan(DateOnly? Anchor, string? Kind, int OffsetDays, string CadenceType, int? Interval, bool NoReviews = false);

    /// <summary>Where one customer's dates are counted from, and how often: for a review, how often was agreed in their account plan, or the service they bought says. Otherwise as the rule says.</summary>
    private static Plan PlanFor(SamCalendarScheduleRule rule, SamCalendarRuleAccountSetting? setting, SamAccountProfile? profile,
        List<SharedAccountRenewal> renewals, IReadOnlyDictionary<Guid, SamService> services, int? agreed, DateOnly today)
    {
        var (anchor, kind) = CalendarScheduleCalculator.ResolveAnchorDate(rule.AnchorSource, setting?.CustomAnchorDate, profile?.NextRenewalDate,
            renewals.Select(r => (r.EndDate, r.IsExpired)).ToList(), today);
        if (rule.EventType != "QBR") return new Plan(anchor, kind, rule.OffsetDays, rule.CadenceType, rule.CustomIntervalDays);
        const string months = CalendarScheduleCalculator.EveryMonths;
        if (CalendarScheduleCalculator.ReviewsFrom(renewals, services, today, agreed) is not { } bought)
            return agreed is null ? new Plan(anchor, kind, rule.OffsetDays, rule.CadenceType, rule.CustomIntervalDays) : new Plan(anchor, kind, rule.OffsetDays, months, agreed);
        if (bought.Last is not DateOnly last) return new Plan(null, "Service", 0, months, 12, NoReviews: true);
        // A date somebody pinned for this customer still wins; only how often comes from the plan or service
        return kind == "CustomAnchor" ? new Plan(anchor, kind, rule.OffsetDays, months, bought.Months) : new Plan(last, "Service", 0, months, bought.Months);
    }

    /// <param name="automatic">The hourly run: it leaves alone any meeting somebody has changed by hand.</param>
    public async Task<CalendarSyncResultDto?> SyncRuleEventsAsync(Guid ruleId, string actorEmail, CancellationToken ct = default, bool automatic = false)
    {
        var rule = await ruleDb.CalendarScheduleRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (rule is null) return null;

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var today = LondonClock.Today();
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
            .ToDictionary(g => g.Key, g => g.ToList());
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var agreed = await db.AccountPlans.AsNoTracking().Where(p => p.QbrCadenceMonths != null).ToDictionaryAsync(p => p.AccountId, p => p.QbrCadenceMonths, ct);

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
        var changed = false;
        var activeCount = 0;
        var omittedCount = 0;
        var missingAnchorCount = 0;

        foreach (var acc in accounts)
        {
            settings.TryGetValue(acc.Id, out var setting);
            var accEvents = existingEvents.Where(e => e.AccountId == acc.Id).ToList();

            // Planned meetings from today on are the rule's to move. Ones already past, deleted, or (hourly) changed by hand are not: only the rule leaves both times the same
            var open = accEvents.Where(e => e.Status == "Planned" && e.ArchivedAt is null && e.ScheduledDate >= today
                && !(automatic && e.UpdatedAt != e.CreatedAt)).ToList();

            // KEEP IN STEP: InMemoryCalendarService. A customer who has left has no more meetings
            if (acc.RetiredAt is not null)
            {
                changed |= open.Count > 0;
                db.CalendarEvents.RemoveRange(open);
                continue;
            }

            if (setting?.IsOmitted == true)
            {
                omittedCount++;
                changed |= accEvents.Any(e => e.Status == "Planned");
                db.CalendarEvents.RemoveRange(accEvents.Where(e => e.Status == "Planned"));
                continue;
            }

            profiles.TryGetValue(acc.Id, out var prof);
            renewalsByAcc.TryGetValue(acc.Id, out var accRenewals);

            var plan = PlanFor(rule, setting, prof, accRenewals ?? [], services, agreed.GetValueOrDefault(acc.Id), today);

            if (plan.Anchor is not DateOnly anchorDate)
            {
                if (!plan.NoReviews) missingAnchorCount++;
                changed |= open.Count > 0;
                db.CalendarEvents.RemoveRange(open);
                continue;
            }

            activeCount++;
            var kept = accEvents.Except(open).Select(e => e.ScheduledDate).ToList();

            var occurrences = CalendarScheduleCalculator.ComputeOccurrenceDates(
                anchorDate,
                setting?.CustomAnchorDate.HasValue ?? false,
                plan.OffsetDays,
                setting?.StaggerOffsetDays ?? 0,
                plan.CadenceType,
                plan.Interval,
                windowStart,
                windowEnd);

            foreach (var (occIndex, date) in occurrences)
            {
                if (CalendarScheduleCalculator.IsAlreadyThere(date, kept, plan.CadenceType, plan.Interval)) continue;
                // KEEP IN STEP: InMemoryCalendarService. Counting back never invents a missed meeting
                if (occIndex < 0 && date < today) continue;

                generatedCount++;
                // One already on that day stays the same meeting, so a link to it still works
                if (open.Find(e => e.ScheduledDate == date) is { } same)
                {
                    open.Remove(same);
                    (same.Title, same.EventType, same.Notes, same.OccurrenceIndex) = (CalendarScheduleCalculator.BuildEventTitle(rule.Name, acc.Name), rule.EventType, rule.Description, occIndex);
                    continue;
                }

                changed = true;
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
            }

            changed |= open.Count > 0;
            db.CalendarEvents.RemoveRange(open);
        }

        if (changed || !automatic) CalendarAudit.Add(db, actor, "CalendarRuleSynced", "calendar_schedule_rules", rule.Id, new { generatedCount, activeCount, omittedCount, missingAnchorCount }, now);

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
