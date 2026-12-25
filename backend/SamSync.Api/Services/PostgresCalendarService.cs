using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Services;

public sealed class PostgresCalendarService(
    PlatformDbContext db,
    [FromKeyedServices(DataModes.LiveDbKey)] PlatformDbContext? liveDb = null,
    ActiveDataMode? dataMode = null) : ICalendarService
{
    // Issue #319: rules are shared, so demo mode reads and saves live's; events and per-account settings stay on db.
    private readonly PlatformDbContext ruleDb = db.ReferenceDb(liveDb, dataMode);
    private PostgresCalendarFeed feed => new(db, ruleDb);
    private PostgresCalendarRulePlanner planner => new(db, ruleDb);

    public Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(
        DateOnly from,
        DateOnly to,
        string? accountId,
        string? eventType,
        CancellationToken ct = default) =>
        feed.GetEventsAsync(from, to, accountId, eventType, ct);

    public Task<IReadOnlyList<CalendarRuleWithAccountsDto>> GetRulesAsync(CancellationToken ct = default) =>
        planner.GetRulesAsync(ct);

    public Task<CalendarSyncResultDto?> SyncRuleEventsAsync(Guid ruleId, string actorEmail, CancellationToken ct = default) =>
        planner.SyncRuleEventsAsync(ruleId, actorEmail, ct);

    public async Task<CalendarEventDto> CreateEventAsync(
        CreateCalendarEventRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(request.AccountId, out var accountId))
        {
            throw new ArgumentException("Valid accountId GUID is required.");
        }
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new ArgumentException("Title is required.");
        }
        if (!CalendarScheduleCalculator.ValidEventTypes.Contains(request.EventType))
        {
            throw new ArgumentException($"Invalid eventType '{request.EventType}'.");
        }
        if (!DateOnly.TryParse(request.ScheduledDate, out var scheduledDate))
        {
            throw new ArgumentException("Valid scheduledDate (yyyy-MM-dd) is required.");
        }
        var status = string.IsNullOrWhiteSpace(request.Status) ? "Planned" : request.Status.Trim();
        if (!CalendarScheduleCalculator.ValidStatuses.Contains(status))
        {
            throw new ArgumentException($"Invalid status '{status}'.");
        }

        var account = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct)
            ?? throw new ArgumentException($"Account '{accountId}' was not found.");

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var entity = new SamCalendarEvent
        {
            Id = Guid.NewGuid(),
            RuleId = null,
            AccountId = accountId,
            Title = request.Title.Trim(),
            EventType = request.EventType,
            ScheduledDate = scheduledDate,
            OccurrenceIndex = 0,
            Status = status,
            IsDateOverridden = false,
            Notes = request.Notes?.Trim() ?? string.Empty,
            StartsAt = CalendarScheduleCalculator.StartFrom(request.StartTime, scheduledDate),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedByUserId = actor?.Id
        };

        db.CalendarEvents.Add(entity);
        CalendarAudit.Add(db, actor, "CalendarEventCreated", "calendar_events", entity.Id, new { entity.AccountId, entity.Title, entity.EventType, ScheduledDate = entity.ScheduledDate.ToString("yyyy-MM-dd") }, now);

        await db.SaveChangesAsync(ct);

        return ToDto(entity, account.Name, null, account.AccountManager);
    }

    public async Task<RescheduleResultDto?> UpdateEventAsync(
        Guid id,
        UpdateCalendarEventRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        var entity = await db.CalendarEvents.FirstOrDefaultAsync(e => e.Id == id && e.ArchivedAt == null, ct);
        if (entity is null) return null;

        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == entity.AccountId, ct);
        var ruleName = entity.RuleId is Guid rid
            ? await ruleDb.CalendarScheduleRules.AsNoTracking().Where(r => r.Id == rid).Select(r => r.Name).FirstOrDefaultAsync(ct)
            : null;

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        if (!string.IsNullOrWhiteSpace(request.Title))
        {
            entity.Title = request.Title.Trim();
        }
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!CalendarScheduleCalculator.ValidStatuses.Contains(request.Status))
            {
                throw new ArgumentException($"Invalid status '{request.Status}'.");
            }
            entity.Status = request.Status;
        }
        if (request.Notes is not null)
        {
            entity.Notes = request.Notes.Trim();
        }

        var cascadedCount = 0;
        var deltaDays = 0;
        var oldDate = entity.ScheduledDate;

        if (!string.IsNullOrWhiteSpace(request.ScheduledDate))
        {
            if (!DateOnly.TryParse(request.ScheduledDate, out var newDate))
            {
                throw new ArgumentException("Valid scheduledDate (yyyy-MM-dd) is required.");
            }

            if (newDate != oldDate)
            {
                deltaDays = newDate.DayNumber - oldDate.DayNumber;
                entity.ScheduledDate = newDate;
                entity.IsDateOverridden = true;
                entity.StartsAt = CalendarScheduleCalculator.StartFrom(UkTime.Clock(entity.StartsAt), newDate);

                if (request.CascadeFuture && entity.RuleId is Guid ruleId)
                {
                    var futureEvents = await db.CalendarEvents
                        .Where(e => e.RuleId == ruleId
                                    && e.AccountId == entity.AccountId
                                    && e.Id != entity.Id
                                    && e.ScheduledDate > oldDate
                                    && e.ArchivedAt == null
                                    && (e.Status == "Planned" || e.Status == "Confirmed"))
                        .ToListAsync(ct);

                    foreach (var fe in futureEvents)
                    {
                        fe.ScheduledDate = fe.ScheduledDate.AddDays(deltaDays);
                        fe.StartsAt = CalendarScheduleCalculator.StartFrom(UkTime.Clock(fe.StartsAt), fe.ScheduledDate);
                        fe.IsDateOverridden = true;
                        fe.UpdatedAt = now;
                        fe.UpdatedByUserId = actor?.Id;
                        cascadedCount++;
                    }

                    var setting = await db.CalendarRuleAccountSettings
                        .FirstOrDefaultAsync(s => s.RuleId == ruleId && s.AccountId == entity.AccountId, ct);

                    if (setting is null)
                    {
                        db.CalendarRuleAccountSettings.Add(new SamCalendarRuleAccountSetting
                        {
                            Id = Guid.NewGuid(),
                            RuleId = ruleId,
                            AccountId = entity.AccountId,
                            IsOmitted = false,
                            CustomAnchorDate = newDate,
                            StaggerOffsetDays = 0,
                            UpdatedAt = now,
                            UpdatedByUserId = actor?.Id
                        });
                    }
                    else
                    {
                        setting.CustomAnchorDate = newDate;
                        setting.StaggerOffsetDays = 0;
                        setting.UpdatedAt = now;
                        setting.UpdatedByUserId = actor?.Id;
                    }
                }
            }
        }

        if (request.StartTime is not null) entity.StartsAt = CalendarScheduleCalculator.StartFrom(request.StartTime, entity.ScheduledDate);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        CalendarAudit.Add(db, actor, deltaDays != 0 ? "CalendarEventRescheduled" : "CalendarEventUpdated", "calendar_events", entity.Id, new
        {
            entity.AccountId,
            OldDate = oldDate.ToString("yyyy-MM-dd"),
            NewDate = entity.ScheduledDate.ToString("yyyy-MM-dd"),
            DeltaDays = deltaDays,
            CascadedCount = cascadedCount,
            entity.Status
        }, now);

        await db.SaveChangesAsync(ct);

        return new RescheduleResultDto
        {
            UpdatedEvent = ToDto(entity, account?.Name ?? string.Empty, ruleName, account?.AccountManager),
            CascadedCount = cascadedCount,
            DeltaDays = deltaDays
        };
    }

    public async Task<bool> DeleteEventAsync(Guid id, string actorEmail, CancellationToken ct = default)
    {
        var entity = await db.CalendarEvents.FirstOrDefaultAsync(e => e.Id == id && e.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        // A rule plans its meetings again every hour, so one it made is put away instead of removed, or it would come straight back
        if (entity.RuleId is null) db.CalendarEvents.Remove(entity);
        else (entity.ArchivedAt, entity.UpdatedAt, entity.UpdatedByUserId) = (DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, actor?.Id);
        CalendarAudit.Add(db, actor, "CalendarEventDeleted", "calendar_events", entity.Id, new { entity.AccountId, entity.Title }, DateTimeOffset.UtcNow);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<CalendarRuleWithAccountsDto> CreateRuleAsync(
        UpsertCalendarRuleRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        CalendarScheduleCalculator.ValidateRuleRequest(request);
        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        var rule = new SamCalendarScheduleRule
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            EventType = request.EventType,
            CadenceType = request.CadenceType,
            CustomIntervalDays = request.CadenceType == "CustomDays" ? request.CustomIntervalDays : null,
            AnchorSource = request.AnchorSource,
            OffsetDays = request.OffsetDays,
            HorizonMonths = request.HorizonMonths,
            Description = request.Description?.Trim() ?? string.Empty,
            IsActive = request.IsActive,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedByUserId = actor?.Id
        };

        ruleDb.CalendarScheduleRules.Add(rule);
        CalendarAudit.Add(ruleDb, actor, "CalendarRuleCreated", "calendar_schedule_rules", rule.Id, new { rule.Name, rule.EventType, rule.CadenceType, rule.AnchorSource, rule.OffsetDays }, now);

        await ruleDb.SaveChangesAsync(ct);
        await db.MirrorReferenceIfDemoAsync(ruleDb, ct);   // demo events and settings point at it

        if (request.AutoGenerate && rule.IsActive)
        {
            await SyncRuleEventsAsync(rule.Id, actorEmail, ct);
        }

        var all = await GetRulesAsync(ct);
        return all.First(r => r.Rule.Id == rule.Id.ToString());
    }

    public async Task<CalendarRuleWithAccountsDto?> UpdateRuleAsync(
        Guid id,
        UpsertCalendarRuleRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        CalendarScheduleCalculator.ValidateRuleRequest(request);
        var rule = await ruleDb.CalendarScheduleRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null) return null;

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        rule.Name = request.Name.Trim();
        rule.EventType = request.EventType;
        rule.CadenceType = request.CadenceType;
        rule.CustomIntervalDays = request.CadenceType == "CustomDays" ? request.CustomIntervalDays : null;
        rule.AnchorSource = request.AnchorSource;
        rule.OffsetDays = request.OffsetDays;
        rule.HorizonMonths = request.HorizonMonths;
        rule.Description = request.Description?.Trim() ?? string.Empty;
        rule.IsActive = request.IsActive;
        rule.UpdatedAt = now;
        rule.UpdatedByUserId = actor?.Id;

        CalendarAudit.Add(ruleDb, actor, "CalendarRuleUpdated", "calendar_schedule_rules", rule.Id, new { rule.Name, rule.IsActive, rule.CadenceType, rule.AnchorSource, rule.OffsetDays }, now);

        await ruleDb.SaveChangesAsync(ct);

        if (request.AutoGenerate || !rule.IsActive)
        {
            await SyncRuleEventsAsync(rule.Id, actorEmail, ct);
        }

        var all = await GetRulesAsync(ct);
        return all.FirstOrDefault(r => r.Rule.Id == rule.Id.ToString());
    }

    public async Task<bool> DeleteRuleAsync(Guid id, string actorEmail, CancellationToken ct = default)
    {
        var rule = await ruleDb.CalendarScheduleRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null) return false;

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        ruleDb.CalendarScheduleRules.Remove(rule);
        CalendarAudit.Add(ruleDb, actor, "CalendarRuleDeleted", "calendar_schedule_rules", rule.Id, new { rule.Name }, DateTimeOffset.UtcNow);

        await ruleDb.SaveChangesAsync(ct);
        // Live's ON DELETE CASCADE can't reach the demo database: drop the demo copy, which takes its events and settings.
        if (!ReferenceEquals(ruleDb, db) && await db.CalendarScheduleRules.FirstOrDefaultAsync(r => r.Id == id, ct) is { } copy)
        {
            db.CalendarScheduleRules.Remove(copy);
            await db.SaveChangesAsync(ct);
        }
        return true;
    }

    public async Task<CalendarRuleAccountSettingDto?> UpdateRuleAccountSettingAsync(
        Guid ruleId,
        string accountIdRaw,
        UpdateRuleAccountSettingRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(accountIdRaw, out var accountId))
        {
            throw new ArgumentException("Valid accountId GUID is required.");
        }

        var ruleExists = await ruleDb.CalendarScheduleRules.AsNoTracking().AnyAsync(r => r.Id == ruleId, ct);
        var accExists = await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (!ruleExists || !accExists) return null;

        DateOnly? customAnchor = null;
        if (!string.IsNullOrWhiteSpace(request.CustomAnchorDate))
        {
            if (!DateOnly.TryParse(request.CustomAnchorDate, out var parsedAnchor))
            {
                throw new ArgumentException("Invalid customAnchorDate (expected yyyy-MM-dd).");
            }
            customAnchor = parsedAnchor;
        }

        var actor = await CalendarAudit.FindActorAsync(db, actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        var setting = await db.CalendarRuleAccountSettings
            .FirstOrDefaultAsync(s => s.RuleId == ruleId && s.AccountId == accountId, ct);

        if (setting is null)
        {
            setting = new SamCalendarRuleAccountSetting
            {
                Id = Guid.NewGuid(),
                RuleId = ruleId,
                AccountId = accountId,
                IsOmitted = request.IsOmitted,
                CustomAnchorDate = customAnchor,
                StaggerOffsetDays = request.StaggerOffsetDays,
                UpdatedAt = now,
                UpdatedByUserId = actor?.Id
            };
            db.CalendarRuleAccountSettings.Add(setting);
        }
        else
        {
            setting.IsOmitted = request.IsOmitted;
            setting.CustomAnchorDate = customAnchor;
            setting.StaggerOffsetDays = request.StaggerOffsetDays;
            setting.UpdatedAt = now;
            setting.UpdatedByUserId = actor?.Id;
        }

        if (request.IsOmitted)
        {
            var planned = await db.CalendarEvents
                .Where(e => e.RuleId == ruleId && e.AccountId == accountId && e.Status == "Planned")
                .ToListAsync(ct);
            db.CalendarEvents.RemoveRange(planned);
        }

        CalendarAudit.Add(db, actor, "CalendarRuleAccountUpdated", "calendar_rule_account_settings", setting.Id, new { ruleId, accountId, request.IsOmitted, request.CustomAnchorDate, request.StaggerOffsetDays }, now);

        await db.SaveChangesAsync(ct);

        if (request.Regenerate && !request.IsOmitted)
        {
            await SyncRuleEventsAsync(ruleId, actorEmail, ct);
        }

        var rules = await GetRulesAsync(ct);
        return rules.FirstOrDefault(r => r.Rule.Id == ruleId.ToString())
            ?.Accounts.FirstOrDefault(a => a.AccountId == accountId.ToString());
    }

    private static CalendarEventDto ToDto(SamCalendarEvent e, string accountName, string? ruleName, string? ownerName) => new()
    {
        Id = e.Id.ToString(),
        RuleId = e.RuleId?.ToString(),
        RuleName = ruleName,
        AccountId = e.AccountId.ToString(),
        AccountName = accountName,
        Title = e.Title,
        EventType = e.EventType,
        Source = e.RuleId.HasValue ? "Preplanned" : "Manual",
        ScheduledDate = e.ScheduledDate.ToString("yyyy-MM-dd"),
        OccurrenceIndex = e.OccurrenceIndex,
        Status = e.Status,
        IsDateOverridden = e.IsDateOverridden,
        CanReschedule = true,
        CascadeSupported = e.RuleId.HasValue,
        LinkUrl = $"/accounts/{e.AccountId}",
        Notes = e.Notes,
        OwnerName = ownerName,
        StartTime = UkTime.Clock(e.StartsAt),
        DurationMinutes = e.DurationMinutes,
        Attendees = e.Attendees,
        JoinUrl = e.JoinUrl
    };
}
