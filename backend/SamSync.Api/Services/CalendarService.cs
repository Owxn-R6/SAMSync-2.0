using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Services;

public interface ICalendarService
{
    Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(
        DateOnly from,
        DateOnly to,
        string? accountId,
        string? eventType,
        CancellationToken ct = default);

    Task<CalendarEventDto> CreateEventAsync(
        CreateCalendarEventRequest request,
        string actorEmail,
        CancellationToken ct = default);

    Task<RescheduleResultDto?> UpdateEventAsync(
        Guid id,
        UpdateCalendarEventRequest request,
        string actorEmail,
        CancellationToken ct = default);

    Task<bool> DeleteEventAsync(Guid id, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<CalendarRuleWithAccountsDto>> GetRulesAsync(CancellationToken ct = default);

    Task<CalendarRuleWithAccountsDto> CreateRuleAsync(
        UpsertCalendarRuleRequest request,
        string actorEmail,
        CancellationToken ct = default);

    Task<CalendarRuleWithAccountsDto?> UpdateRuleAsync(
        Guid id,
        UpsertCalendarRuleRequest request,
        string actorEmail,
        CancellationToken ct = default);

    Task<bool> DeleteRuleAsync(Guid id, string actorEmail, CancellationToken ct = default);

    Task<CalendarRuleAccountSettingDto?> UpdateRuleAccountSettingAsync(
        Guid ruleId,
        string accountId,
        UpdateRuleAccountSettingRequest request,
        string actorEmail,
        CancellationToken ct = default);

    Task<CalendarSyncResultDto?> SyncRuleEventsAsync(Guid ruleId, string actorEmail, CancellationToken ct = default);
}

internal static class CalendarScheduleCalculator
{
    public static readonly HashSet<string> ValidEventTypes = new(StringComparer.Ordinal)
    {
        "Healthcheck", "QBR", "Reminder", "Consultancy", "Custom"
    };

    public static readonly HashSet<string> ValidCadenceTypes = new(StringComparer.Ordinal)
    {
        "Quarterly", "SemiAnnual", "Annual", "CustomDays"
    };

    public static readonly HashSet<string> ValidAnchorSources = new(StringComparer.Ordinal)
    {
        "RenewalDate", "LicenseEndDate", "Manual"
    };

    public static readonly HashSet<string> ValidStatuses = new(StringComparer.Ordinal)
    {
        "Planned", "Confirmed", "Completed", "Cancelled"
    };

    public static void ValidateRuleRequest(UpsertCalendarRuleRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            throw new ArgumentException("Rule name is required.");
        }
        if (!ValidEventTypes.Contains(req.EventType))
        {
            throw new ArgumentException($"Invalid eventType '{req.EventType}'.");
        }
        if (!ValidCadenceTypes.Contains(req.CadenceType))
        {
            throw new ArgumentException($"Invalid cadenceType '{req.CadenceType}'.");
        }
        if (!ValidAnchorSources.Contains(req.AnchorSource))
        {
            throw new ArgumentException($"Invalid anchorSource '{req.AnchorSource}'.");
        }
        if (req.CadenceType == "CustomDays" && (req.CustomIntervalDays is null || req.CustomIntervalDays < 1 || req.CustomIntervalDays > 1825))
        {
            throw new ArgumentException("customIntervalDays must be between 1 and 1825 when cadenceType is CustomDays.");
        }
        if (req.HorizonMonths < 1 || req.HorizonMonths > 60)
        {
            throw new ArgumentException("horizonMonths must be between 1 and 60.");
        }
    }

    public static DateOnly AddCadence(DateOnly baseDate, int index, string cadenceType, int? customIntervalDays)
    {
        if (index <= 0)
        {
            return baseDate;
        }

        return cadenceType switch
        {
            "Quarterly" => baseDate.AddMonths(3 * index),
            "SemiAnnual" => baseDate.AddMonths(6 * index),
            "Annual" => baseDate.AddYears(index),
            "CustomDays" => baseDate.AddDays((customIntervalDays ?? 90) * index),
            _ => baseDate.AddYears(index)
        };
    }

    public static (DateOnly? Anchor, string? Kind) ResolveAnchorDate(
        string anchorSource,
        DateOnly? customAnchor,
        DateOnly? accountRenewalDate,
        IReadOnlyList<(DateOnly EndDate, bool IsExpired)> renewals,
        DateOnly today)
    {
        if (customAnchor.HasValue)
        {
            return (customAnchor.Value, "CustomAnchor");
        }

        DateOnly? upcomingLicenseEnd = renewals
            .Where(r => !r.IsExpired && r.EndDate >= today)
            .OrderBy(r => r.EndDate)
            .Select(r => (DateOnly?)r.EndDate)
            .FirstOrDefault();

        DateOnly? latestLicenseEnd = renewals
            .OrderByDescending(r => r.EndDate)
            .Select(r => (DateOnly?)r.EndDate)
            .FirstOrDefault();

        return anchorSource switch
        {
            "LicenseEndDate" => upcomingLicenseEnd is not null
                ? (upcomingLicenseEnd, "LicenseEndDate")
                : latestLicenseEnd is not null
                    ? (latestLicenseEnd, "LicenseEndDate")
                    : accountRenewalDate is not null
                        ? (accountRenewalDate, "RenewalDate")
                        : (null, null),
            "RenewalDate" => accountRenewalDate is not null
                ? (accountRenewalDate, "RenewalDate")
                : upcomingLicenseEnd is not null
                    ? (upcomingLicenseEnd, "LicenseEndDate")
                    : latestLicenseEnd is not null
                        ? (latestLicenseEnd, "LicenseEndDate")
                        : (null, null),
            _ => (null, null)
        };
    }

    public static List<(int OccurrenceIndex, DateOnly Date)> ComputeOccurrenceDates(
        DateOnly anchorDate,
        bool isCustomAnchor,
        int ruleOffsetDays,
        int staggerOffsetDays,
        string cadenceType,
        int? customIntervalDays,
        DateOnly windowStart,
        DateOnly windowEnd)
    {
        var baseDate = isCustomAnchor
            ? anchorDate.AddDays(staggerOffsetDays)
            : anchorDate.AddDays(ruleOffsetDays + staggerOffsetDays);

        var results = new List<(int, DateOnly)>();
        var index = 0;
        const int maxIterations = 240;

        while (index < maxIterations)
        {
            var dt = AddCadence(baseDate, index, cadenceType, customIntervalDays);
            if (dt > windowEnd)
            {
                break;
            }
            if (dt >= windowStart)
            {
                results.Add((index, dt));
            }
            index++;
        }

        return results;
    }

    public static string BuildEventTitle(string ruleName, string accountName) => $"{ruleName} — {accountName}";
}

public sealed class PostgresCalendarService(PlatformDbContext db) : ICalendarService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(
        DateOnly from,
        DateOnly to,
        string? accountId,
        string? eventType,
        CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .ToDictionaryAsync(a => a.Id, ct);

        var profiles = await db.AccountProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.AccountId, ct);

        var renewals = await db.AccountRenewals.AsNoTracking()
            .Where(r => r.ArchivedAt == null && r.EndDate >= from && r.EndDate <= to)
            .ToListAsync(ct);

        var projects = await db.ConsultancyProjects.AsNoTracking()
            .Where(p => p.ArchivedAt == null && p.BookedAt != null)
            .ToListAsync(ct);

        var projectLookup = projects.ToDictionary(p => p.Id);

        var tasks = await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.BookedAt != null)
            .ToListAsync(ct);

        var users = await db.Users.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var rules = await db.CalendarScheduleRules.AsNoTracking()
            .ToDictionaryAsync(r => r.Id, ct);

        var omittedPairs = await db.CalendarRuleAccountSettings.AsNoTracking()
            .Where(s => s.IsOmitted)
            .Select(s => new { s.RuleId, s.AccountId })
            .ToListAsync(ct);
        var omittedSet = omittedPairs.Select(x => (x.RuleId, x.AccountId)).ToHashSet();

        var storedEvents = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.ScheduledDate >= from && e.ScheduledDate <= to)
            .ToListAsync(ct);

        var items = new List<CalendarEventDto>();
        var renewalKeys = new HashSet<(Guid AccountId, DateOnly EndDate)>();

        foreach (var r in renewals)
        {
            if (!accounts.TryGetValue(r.AccountId, out var acc)) continue;
            renewalKeys.Add((r.AccountId, r.EndDate));
            items.Add(new CalendarEventDto
            {
                Id = $"ren:{r.Id}",
                AccountId = r.AccountId.ToString(),
                AccountName = acc.Name,
                Title = $"{acc.Name} — License Expiry ({r.LicenseCount:N0} seats)",
                EventType = "LicenseEnd",
                Source = "Renewal",
                ScheduledDate = r.EndDate.ToString("yyyy-MM-dd"),
                Status = r.IsExpired ? "Completed" : r.IsNoticeServed ? "Confirmed" : "Planned",
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = $"/accounts/{r.AccountId}",
                Notes = r.Note ?? string.Empty,
                OwnerName = acc.AccountManager,
                Expired = r.IsExpired,
                NoticeServed = r.IsNoticeServed,
                LicenseCount = r.LicenseCount,
                BillingSchedule = r.BillingSchedule ?? acc.BillingSchedule
            });
        }

        foreach (var p in profiles.Values)
        {
            if (p.NextRenewalDate is not DateOnly rd || rd < from || rd > to) continue;
            if (!accounts.TryGetValue(p.AccountId, out var acc)) continue;
            if (renewalKeys.Contains((p.AccountId, rd))) continue;

            items.Add(new CalendarEventDto
            {
                Id = $"acc-ren:{p.AccountId}",
                AccountId = p.AccountId.ToString(),
                AccountName = acc.Name,
                Title = $"{acc.Name} — Account Renewal",
                EventType = "Renewal",
                Source = "Account",
                ScheduledDate = rd.ToString("yyyy-MM-dd"),
                Status = "Planned",
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = $"/accounts/{p.AccountId}",
                Notes = string.Empty,
                OwnerName = acc.AccountManager,
                BillingSchedule = acc.BillingSchedule
            });
        }

        foreach (var p in projects)
        {
            var booked = DateOnly.FromDateTime(p.BookedAt!.Value.UtcDateTime);
            if (booked < from || booked > to) continue;
            if (!accounts.TryGetValue(p.AccountId, out var acc)) continue;
            var consultant = p.ConsultantUserId is Guid cid && users.TryGetValue(cid, out var cn) ? cn : null;

            items.Add(new CalendarEventDto
            {
                Id = $"prj:{p.Id}",
                AccountId = p.AccountId.ToString(),
                AccountName = acc.Name,
                Title = p.ProjectName,
                EventType = "Consultancy",
                Source = "ConsultancyProject",
                ScheduledDate = booked.ToString("yyyy-MM-dd"),
                Status = p.StatusCode,
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = $"/consultancy/{p.Id}",
                Notes = p.Description ?? string.Empty,
                OwnerName = consultant,
                WorkType = p.WorkTypeCode
            });
        }

        foreach (var t in tasks)
        {
            var booked = DateOnly.FromDateTime(t.BookedAt!.Value.UtcDateTime);
            if (booked < from || booked > to) continue;
            if (t.ProjectId is not Guid pid || !projectLookup.TryGetValue(pid, out var parent)) continue;
            if (!accounts.TryGetValue(parent.AccountId, out var acc)) continue;
            var assignee = t.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : null;

            items.Add(new CalendarEventDto
            {
                Id = $"tsk:{t.Id}",
                AccountId = parent.AccountId.ToString(),
                AccountName = acc.Name,
                Title = $"{t.TaskName} ({parent.ProjectName})",
                EventType = "ConsultancyTask",
                Source = "ConsultancyTask",
                ScheduledDate = booked.ToString("yyyy-MM-dd"),
                Status = t.StatusCode,
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = "/tasks",
                Notes = string.Empty,
                OwnerName = assignee,
                WorkType = parent.WorkTypeCode
            });
        }

        foreach (var ce in storedEvents)
        {
            if (ce.RuleId is Guid rid && omittedSet.Contains((rid, ce.AccountId))) continue;
            if (!accounts.TryGetValue(ce.AccountId, out var acc)) continue;
            string? ruleName = ce.RuleId is Guid rGuid && rules.TryGetValue(rGuid, out var rule) ? rule.Name : null;

            items.Add(new CalendarEventDto
            {
                Id = ce.Id.ToString(),
                RuleId = ce.RuleId?.ToString(),
                RuleName = ruleName,
                AccountId = ce.AccountId.ToString(),
                AccountName = acc.Name,
                Title = ce.Title,
                EventType = ce.EventType,
                Source = ce.RuleId.HasValue ? "Preplanned" : "Manual",
                ScheduledDate = ce.ScheduledDate.ToString("yyyy-MM-dd"),
                OccurrenceIndex = ce.OccurrenceIndex,
                Status = ce.Status,
                IsDateOverridden = ce.IsDateOverridden,
                CanReschedule = true,
                CascadeSupported = ce.RuleId.HasValue,
                LinkUrl = $"/accounts/{ce.AccountId}",
                Notes = ce.Notes,
                OwnerName = acc.AccountManager
            });
        }

        IEnumerable<CalendarEventDto> filtered = items;
        if (!string.IsNullOrWhiteSpace(accountId))
        {
            filtered = filtered.Where(x => string.Equals(x.AccountId, accountId.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(eventType))
        {
            filtered = filtered.Where(x => string.Equals(x.EventType, eventType.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        return filtered
            .OrderBy(x => x.ScheduledDate, StringComparer.Ordinal)
            .ThenBy(x => x.AccountName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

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

        var actor = await FindUserByEmailAsync(actorEmail, ct);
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
            CreatedAt = now,
            UpdatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedByUserId = actor?.Id
        };

        db.CalendarEvents.Add(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarEventCreated",
            EntitySchema = "samsync",
            EntityTable = "calendar_events",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.AccountId, entity.Title, entity.EventType, ScheduledDate = entity.ScheduledDate.ToString("yyyy-MM-dd") }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);

        return ToDto(entity, account.Name, null, account.AccountManager);
    }

    public async Task<RescheduleResultDto?> UpdateEventAsync(
        Guid id,
        UpdateCalendarEventRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        var entity = await db.CalendarEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (entity is null) return null;

        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == entity.AccountId, ct);
        var ruleName = entity.RuleId is Guid rid
            ? await db.CalendarScheduleRules.AsNoTracking().Where(r => r.Id == rid).Select(r => r.Name).FirstOrDefaultAsync(ct)
            : null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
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

                if (request.CascadeFuture && entity.RuleId is Guid ruleId)
                {
                    var futureEvents = await db.CalendarEvents
                        .Where(e => e.RuleId == ruleId
                                    && e.AccountId == entity.AccountId
                                    && e.Id != entity.Id
                                    && e.ScheduledDate > oldDate
                                    && (e.Status == "Planned" || e.Status == "Confirmed"))
                        .ToListAsync(ct);

                    foreach (var fe in futureEvents)
                    {
                        fe.ScheduledDate = fe.ScheduledDate.AddDays(deltaDays);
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

        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = deltaDays != 0 ? "CalendarEventRescheduled" : "CalendarEventUpdated",
            EntitySchema = "samsync",
            EntityTable = "calendar_events",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                entity.AccountId,
                OldDate = oldDate.ToString("yyyy-MM-dd"),
                NewDate = entity.ScheduledDate.ToString("yyyy-MM-dd"),
                DeltaDays = deltaDays,
                CascadedCount = cascadedCount,
                entity.Status
            }, JsonOptions),
            OccurredAt = now
        });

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
        var entity = await db.CalendarEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        db.CalendarEvents.Remove(entity);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarEventDeleted",
            EntitySchema = "samsync",
            EntityTable = "calendar_events",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.AccountId, entity.Title }, JsonOptions),
            OccurredAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<CalendarRuleWithAccountsDto>> GetRulesAsync(CancellationToken ct = default)
    {
        var rules = await db.CalendarScheduleRules.AsNoTracking()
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

    public async Task<CalendarRuleWithAccountsDto> CreateRuleAsync(
        UpsertCalendarRuleRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        CalendarScheduleCalculator.ValidateRuleRequest(request);
        var actor = await FindUserByEmailAsync(actorEmail, ct);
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

        db.CalendarScheduleRules.Add(rule);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarRuleCreated",
            EntitySchema = "samsync",
            EntityTable = "calendar_schedule_rules",
            EntityId = rule.Id,
            DiffJson = JsonSerializer.Serialize(new { rule.Name, rule.EventType, rule.CadenceType, rule.AnchorSource, rule.OffsetDays }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);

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
        var rule = await db.CalendarScheduleRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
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

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarRuleUpdated",
            EntitySchema = "samsync",
            EntityTable = "calendar_schedule_rules",
            EntityId = rule.Id,
            DiffJson = JsonSerializer.Serialize(new { rule.Name, rule.IsActive, rule.CadenceType, rule.AnchorSource, rule.OffsetDays }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);

        if (request.AutoGenerate || !rule.IsActive)
        {
            await SyncRuleEventsAsync(rule.Id, actorEmail, ct);
        }

        var all = await GetRulesAsync(ct);
        return all.FirstOrDefault(r => r.Rule.Id == rule.Id.ToString());
    }

    public async Task<bool> DeleteRuleAsync(Guid id, string actorEmail, CancellationToken ct = default)
    {
        var rule = await db.CalendarScheduleRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        db.CalendarScheduleRules.Remove(rule);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarRuleDeleted",
            EntitySchema = "samsync",
            EntityTable = "calendar_schedule_rules",
            EntityId = rule.Id,
            DiffJson = JsonSerializer.Serialize(new { rule.Name }, JsonOptions),
            OccurredAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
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

        var ruleExists = await db.CalendarScheduleRules.AsNoTracking().AnyAsync(r => r.Id == ruleId, ct);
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

        var actor = await FindUserByEmailAsync(actorEmail, ct);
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

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarRuleAccountUpdated",
            EntitySchema = "samsync",
            EntityTable = "calendar_rule_account_settings",
            EntityId = setting.Id,
            DiffJson = JsonSerializer.Serialize(new { ruleId, accountId, request.IsOmitted, request.CustomAnchorDate, request.StaggerOffsetDays }, JsonOptions),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);

        if (request.Regenerate && !request.IsOmitted)
        {
            await SyncRuleEventsAsync(ruleId, actorEmail, ct);
        }

        var rules = await GetRulesAsync(ct);
        return rules.FirstOrDefault(r => r.Rule.Id == ruleId.ToString())
            ?.Accounts.FirstOrDefault(a => a.AccountId == accountId.ToString());
    }

    public async Task<CalendarSyncResultDto?> SyncRuleEventsAsync(Guid ruleId, string actorEmail, CancellationToken ct = default)
    {
        var rule = await db.CalendarScheduleRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (rule is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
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
            db.CalendarEvents.RemoveRange(accEvents.Where(e => e.Status == "Planned"));

            if (anchor is not DateOnly anchorDate)
            {
                missingAnchorCount++;
                continue;
            }

            activeCount++;
            var preservedIndices = accEvents
                .Where(e => e.Status != "Planned")
                .Select(e => e.OccurrenceIndex)
                .ToHashSet();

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
                if (preservedIndices.Contains(occIndex)) continue;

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

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "CalendarRuleSynced",
            EntitySchema = "samsync",
            EntityTable = "calendar_schedule_rules",
            EntityId = rule.Id,
            DiffJson = JsonSerializer.Serialize(new { generatedCount, activeCount, omittedCount, missingAnchorCount }, JsonOptions),
            OccurredAt = now
        });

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

    private Task<SharedUser?> FindUserByEmailAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return Task.FromResult<SharedUser?>(null);
        var norm = email.Trim().ToLowerInvariant();
        return db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == norm, ct);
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
        OwnerName = ownerName
    };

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

public sealed class InMemoryCalendarService : ICalendarService
{
    private readonly InMemoryStore _store;
    private readonly object _gate = new();

    private sealed class MemRule
    {
        public Guid Id { get; init; }
        public string Name { get; set; } = string.Empty;
        public string EventType { get; set; } = "Healthcheck";
        public string CadenceType { get; set; } = "Annual";
        public int? CustomIntervalDays { get; set; }
        public string AnchorSource { get; set; } = "RenewalDate";
        public int OffsetDays { get; set; }
        public int HorizonMonths { get; set; } = 24;
        public string Description { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    private sealed class MemRuleAccountSetting
    {
        public Guid RuleId { get; init; }
        public string AccountId { get; init; } = string.Empty;
        public bool IsOmitted { get; set; }
        public DateOnly? CustomAnchorDate { get; set; }
        public int StaggerOffsetDays { get; set; }
    }

    private sealed class MemCalendarEvent
    {
        public Guid Id { get; init; }
        public Guid? RuleId { get; init; }
        public string AccountId { get; init; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string EventType { get; set; } = "Custom";
        public DateOnly ScheduledDate { get; set; }
        public int OccurrenceIndex { get; init; }
        public string Status { get; set; } = "Planned";
        public bool IsDateOverridden { get; set; }
        public string Notes { get; set; } = string.Empty;
    }

    private readonly List<MemRule> _rules = [];
    private readonly List<MemRuleAccountSetting> _settings = [];
    private readonly List<MemCalendarEvent> _events = [];

    public InMemoryCalendarService(InMemoryStore store)
    {
        _store = store;
        var now = DateTimeOffset.UtcNow;

        var hcRule = new MemRule
        {
            Id = Guid.Parse("10000000-0000-0000-0000-000000000101"),
            Name = "Annual Healthcheck Pre-Planning",
            EventType = "Healthcheck",
            CadenceType = "Annual",
            AnchorSource = "RenewalDate",
            OffsetDays = -60,
            HorizonMonths = 24,
            Description = "Pre-plan annual Snow/SAM Healthcheck consultancy booking 60 days ahead of customer renewal date.",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var qbrRule = new MemRule
        {
            Id = Guid.Parse("10000000-0000-0000-0000-000000000102"),
            Name = "Quarterly Customer QBR",
            EventType = "QBR",
            CadenceType = "Quarterly",
            AnchorSource = "LicenseEndDate",
            OffsetDays = -14,
            HorizonMonths = 24,
            Description = "Quarterly Business Review pre-scheduled relative to each customer license expiry date.",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        _rules.Add(hcRule);
        _rules.Add(qbrRule);
        SyncRuleInternal(hcRule.Id);
        SyncRuleInternal(qbrRule.Id);
    }

    public Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(
        DateOnly from,
        DateOnly to,
        string? accountId,
        string? eventType,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            var accounts = _store.Accounts.ToDictionary(a => a.Id);
            var projectMap = _store.Projects.ToDictionary(p => p.Id);
            var ruleMap = _rules.ToDictionary(r => r.Id, r => r.Name);
            var omittedSet = _settings.Where(s => s.IsOmitted).Select(s => (s.RuleId, s.AccountId)).ToHashSet();

            var items = new List<CalendarEventDto>();
            var renewalKeys = new HashSet<(string AccountId, DateOnly EndDate)>();

            foreach (var r in _store.Renewals)
            {
                if (!DateOnly.TryParse(r.EndDate, out var endDate) || endDate < from || endDate > to) continue;
                renewalKeys.Add((r.AccountId, endDate));
                accounts.TryGetValue(r.AccountId, out var acc);

                items.Add(new CalendarEventDto
                {
                    Id = $"ren:{r.Id}",
                    AccountId = r.AccountId,
                    AccountName = acc?.Name ?? r.AccountName,
                    Title = $"{acc?.Name ?? r.AccountName} — License Expiry ({r.LicenseCount:N0} seats)",
                    EventType = "LicenseEnd",
                    Source = "Renewal",
                    ScheduledDate = endDate.ToString("yyyy-MM-dd"),
                    Status = r.Expired ? "Completed" : r.NoticeServed ? "Confirmed" : "Planned",
                    CanReschedule = false,
                    CascadeSupported = false,
                    LinkUrl = $"/accounts/{r.AccountId}",
                    Notes = r.Note,
                    OwnerName = acc?.AccountManager,
                    Expired = r.Expired,
                    NoticeServed = r.NoticeServed,
                    LicenseCount = r.LicenseCount,
                    BillingSchedule = r.BillingSchedule
                });
            }

            foreach (var acc in _store.Accounts)
            {
                if (!DateOnly.TryParse(acc.RenewalDate, out var rd) || rd < from || rd > to) continue;
                if (renewalKeys.Contains((acc.Id, rd))) continue;

                items.Add(new CalendarEventDto
                {
                    Id = $"acc-ren:{acc.Id}",
                    AccountId = acc.Id,
                    AccountName = acc.Name,
                    Title = $"{acc.Name} — Account Renewal",
                    EventType = "Renewal",
                    Source = "Account",
                    ScheduledDate = rd.ToString("yyyy-MM-dd"),
                    Status = "Planned",
                    CanReschedule = false,
                    CascadeSupported = false,
                    LinkUrl = $"/accounts/{acc.Id}",
                    OwnerName = acc.AccountManager,
                    BillingSchedule = acc.BillingSchedule
                });
            }

            foreach (var p in _store.Projects)
            {
                if (!DateOnly.TryParse(p.BookedDate, out var booked) || booked < from || booked > to) continue;
                items.Add(new CalendarEventDto
                {
                    Id = $"prj:{p.Id}",
                    AccountId = p.AccountId,
                    AccountName = p.AccountName,
                    Title = p.ProjectName,
                    EventType = "Consultancy",
                    Source = "ConsultancyProject",
                    ScheduledDate = booked.ToString("yyyy-MM-dd"),
                    Status = p.Status,
                    CanReschedule = false,
                    CascadeSupported = false,
                    LinkUrl = $"/consultancy/{p.Id}",
                    Notes = p.Description,
                    OwnerName = p.Consultant,
                    WorkType = p.WorkType
                });
            }

            foreach (var t in _store.Tasks)
            {
                if (!DateOnly.TryParse(t.BookedDate, out var booked) || booked < from || booked > to) continue;
                projectMap.TryGetValue(t.ProjectId, out var parent);
                items.Add(new CalendarEventDto
                {
                    Id = $"tsk:{t.Id}",
                    AccountId = parent?.AccountId ?? string.Empty,
                    AccountName = parent?.AccountName ?? string.Empty,
                    Title = $"{t.TaskName} ({t.ProjectName})",
                    EventType = "ConsultancyTask",
                    Source = "ConsultancyTask",
                    ScheduledDate = booked.ToString("yyyy-MM-dd"),
                    Status = t.Status,
                    CanReschedule = false,
                    CascadeSupported = false,
                    LinkUrl = "/tasks",
                    OwnerName = t.AssignedTo,
                    WorkType = parent?.WorkType
                });
            }

            foreach (var ce in _events)
            {
                if (ce.ScheduledDate < from || ce.ScheduledDate > to) continue;
                if (ce.RuleId is Guid rid && omittedSet.Contains((rid, ce.AccountId))) continue;
                accounts.TryGetValue(ce.AccountId, out var acc);
                var ruleName = ce.RuleId is Guid rGuid && ruleMap.TryGetValue(rGuid, out var rn) ? rn : null;

                items.Add(ToDto(ce, acc?.Name ?? string.Empty, ruleName, acc?.AccountManager));
            }

            IEnumerable<CalendarEventDto> filtered = items;
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                filtered = filtered.Where(x => string.Equals(x.AccountId, accountId.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(eventType))
            {
                filtered = filtered.Where(x => string.Equals(x.EventType, eventType.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            IReadOnlyList<CalendarEventDto> result = filtered
                .OrderBy(x => x.ScheduledDate, StringComparer.Ordinal)
                .ThenBy(x => x.AccountName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<CalendarEventDto> CreateEventAsync(CreateCalendarEventRequest request, string actorEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title)) throw new ArgumentException("Title is required.");
        if (!CalendarScheduleCalculator.ValidEventTypes.Contains(request.EventType)) throw new ArgumentException($"Invalid eventType '{request.EventType}'.");
        if (!DateOnly.TryParse(request.ScheduledDate, out var scheduledDate)) throw new ArgumentException("Valid scheduledDate is required.");
        var status = string.IsNullOrWhiteSpace(request.Status) ? "Planned" : request.Status.Trim();
        if (!CalendarScheduleCalculator.ValidStatuses.Contains(status)) throw new ArgumentException($"Invalid status '{status}'.");

        lock (_gate)
        {
            var acc = _store.Accounts.FirstOrDefault(a => string.Equals(a.Id, request.AccountId, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Account '{request.AccountId}' was not found.");

            var entity = new MemCalendarEvent
            {
                Id = Guid.NewGuid(),
                RuleId = null,
                AccountId = acc.Id,
                Title = request.Title.Trim(),
                EventType = request.EventType,
                ScheduledDate = scheduledDate,
                OccurrenceIndex = 0,
                Status = status,
                IsDateOverridden = false,
                Notes = request.Notes?.Trim() ?? string.Empty
            };
            _events.Add(entity);
            return Task.FromResult(ToDto(entity, acc.Name, null, acc.AccountManager));
        }
    }

    public Task<RescheduleResultDto?> UpdateEventAsync(Guid id, UpdateCalendarEventRequest request, string actorEmail, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var entity = _events.FirstOrDefault(e => e.Id == id);
            if (entity is null) return Task.FromResult<RescheduleResultDto?>(null);

            var acc = _store.Accounts.FirstOrDefault(a => a.Id == entity.AccountId);
            var ruleName = entity.RuleId is Guid rid ? _rules.FirstOrDefault(r => r.Id == rid)?.Name : null;

            if (!string.IsNullOrWhiteSpace(request.Title)) entity.Title = request.Title.Trim();
            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                if (!CalendarScheduleCalculator.ValidStatuses.Contains(request.Status))
                    throw new ArgumentException($"Invalid status '{request.Status}'.");
                entity.Status = request.Status;
            }
            if (request.Notes is not null) entity.Notes = request.Notes.Trim();

            var cascadedCount = 0;
            var deltaDays = 0;

            if (!string.IsNullOrWhiteSpace(request.ScheduledDate))
            {
                if (!DateOnly.TryParse(request.ScheduledDate, out var newDate))
                    throw new ArgumentException("Valid scheduledDate is required.");

                var oldDate = entity.ScheduledDate;
                if (newDate != oldDate)
                {
                    deltaDays = newDate.DayNumber - oldDate.DayNumber;
                    entity.ScheduledDate = newDate;
                    entity.IsDateOverridden = true;

                    if (request.CascadeFuture && entity.RuleId is Guid ruleId)
                    {
                        foreach (var fe in _events.Where(e => e.RuleId == ruleId
                                                              && e.AccountId == entity.AccountId
                                                              && e.Id != entity.Id
                                                              && e.ScheduledDate > oldDate
                                                              && (e.Status == "Planned" || e.Status == "Confirmed")))
                        {
                            fe.ScheduledDate = fe.ScheduledDate.AddDays(deltaDays);
                            fe.IsDateOverridden = true;
                            cascadedCount++;
                        }

                        var setting = _settings.FirstOrDefault(s => s.RuleId == ruleId && s.AccountId == entity.AccountId);
                        if (setting is null)
                        {
                            _settings.Add(new MemRuleAccountSetting
                            {
                                RuleId = ruleId,
                                AccountId = entity.AccountId,
                                IsOmitted = false,
                                CustomAnchorDate = newDate,
                                StaggerOffsetDays = 0
                            });
                        }
                        else
                        {
                            setting.CustomAnchorDate = newDate;
                            setting.StaggerOffsetDays = 0;
                        }
                    }
                }
            }

            return Task.FromResult<RescheduleResultDto?>(new RescheduleResultDto
            {
                UpdatedEvent = ToDto(entity, acc?.Name ?? string.Empty, ruleName, acc?.AccountManager),
                CascadedCount = cascadedCount,
                DeltaDays = deltaDays
            });
        }
    }

    public Task<bool> DeleteEventAsync(Guid id, string actorEmail, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var removed = _events.RemoveAll(e => e.Id == id) > 0;
            return Task.FromResult(removed);
        }
    }

    public Task<IReadOnlyList<CalendarRuleWithAccountsDto>> GetRulesAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(BuildRulesSnapshot());
        }
    }

    public Task<CalendarRuleWithAccountsDto> CreateRuleAsync(UpsertCalendarRuleRequest request, string actorEmail, CancellationToken ct = default)
    {
        CalendarScheduleCalculator.ValidateRuleRequest(request);
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            var rule = new MemRule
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
                UpdatedAt = now
            };
            _rules.Add(rule);
            if (request.AutoGenerate && rule.IsActive) SyncRuleInternal(rule.Id);
            return Task.FromResult(BuildRulesSnapshot().First(r => r.Rule.Id == rule.Id.ToString()));
        }
    }

    public Task<CalendarRuleWithAccountsDto?> UpdateRuleAsync(Guid id, UpsertCalendarRuleRequest request, string actorEmail, CancellationToken ct = default)
    {
        CalendarScheduleCalculator.ValidateRuleRequest(request);
        lock (_gate)
        {
            var rule = _rules.FirstOrDefault(r => r.Id == id);
            if (rule is null) return Task.FromResult<CalendarRuleWithAccountsDto?>(null);

            rule.Name = request.Name.Trim();
            rule.EventType = request.EventType;
            rule.CadenceType = request.CadenceType;
            rule.CustomIntervalDays = request.CadenceType == "CustomDays" ? request.CustomIntervalDays : null;
            rule.AnchorSource = request.AnchorSource;
            rule.OffsetDays = request.OffsetDays;
            rule.HorizonMonths = request.HorizonMonths;
            rule.Description = request.Description?.Trim() ?? string.Empty;
            rule.IsActive = request.IsActive;
            rule.UpdatedAt = DateTimeOffset.UtcNow;

            if (request.AutoGenerate || !rule.IsActive) SyncRuleInternal(rule.Id);
            return Task.FromResult<CalendarRuleWithAccountsDto?>(BuildRulesSnapshot().FirstOrDefault(r => r.Rule.Id == rule.Id.ToString()));
        }
    }

    public Task<bool> DeleteRuleAsync(Guid id, string actorEmail, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var removed = _rules.RemoveAll(r => r.Id == id) > 0;
            if (removed)
            {
                _settings.RemoveAll(s => s.RuleId == id);
                _events.RemoveAll(e => e.RuleId == id);
            }
            return Task.FromResult(removed);
        }
    }

    public Task<CalendarRuleAccountSettingDto?> UpdateRuleAccountSettingAsync(
        Guid ruleId,
        string accountId,
        UpdateRuleAccountSettingRequest request,
        string actorEmail,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            var rule = _rules.FirstOrDefault(r => r.Id == ruleId);
            var acc = _store.Accounts.FirstOrDefault(a => string.Equals(a.Id, accountId, StringComparison.OrdinalIgnoreCase));
            if (rule is null || acc is null) return Task.FromResult<CalendarRuleAccountSettingDto?>(null);

            DateOnly? customAnchor = null;
            if (!string.IsNullOrWhiteSpace(request.CustomAnchorDate))
            {
                if (!DateOnly.TryParse(request.CustomAnchorDate, out var parsed))
                    throw new ArgumentException("Invalid customAnchorDate (expected yyyy-MM-dd).");
                customAnchor = parsed;
            }

            var setting = _settings.FirstOrDefault(s => s.RuleId == ruleId && s.AccountId == acc.Id);
            if (setting is null)
            {
                setting = new MemRuleAccountSetting
                {
                    RuleId = ruleId,
                    AccountId = acc.Id,
                    IsOmitted = request.IsOmitted,
                    CustomAnchorDate = customAnchor,
                    StaggerOffsetDays = request.StaggerOffsetDays
                };
                _settings.Add(setting);
            }
            else
            {
                setting.IsOmitted = request.IsOmitted;
                setting.CustomAnchorDate = customAnchor;
                setting.StaggerOffsetDays = request.StaggerOffsetDays;
            }

            if (request.IsOmitted)
            {
                _events.RemoveAll(e => e.RuleId == ruleId && e.AccountId == acc.Id && e.Status == "Planned");
            }
            else if (request.Regenerate)
            {
                SyncRuleInternal(ruleId);
            }

            return Task.FromResult(BuildRulesSnapshot()
                .FirstOrDefault(r => r.Rule.Id == ruleId.ToString())
                ?.Accounts.FirstOrDefault(a => a.AccountId == acc.Id));
        }
    }

    public Task<CalendarSyncResultDto?> SyncRuleEventsAsync(Guid ruleId, string actorEmail, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(SyncRuleInternal(ruleId));
        }
    }

    private CalendarSyncResultDto? SyncRuleInternal(Guid ruleId)
    {
        var rule = _rules.FirstOrDefault(r => r.Id == ruleId);
        if (rule is null) return null;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var windowStart = today.AddDays(-30);
        var windowEnd = today.AddMonths(rule.HorizonMonths);

        if (!rule.IsActive)
        {
            _events.RemoveAll(e => e.RuleId == ruleId && e.Status == "Planned");
            return new CalendarSyncResultDto
            {
                RuleId = rule.Id.ToString(),
                GeneratedCount = 0,
                ActiveAccountsCount = 0,
                OmittedAccountsCount = _settings.Count(s => s.RuleId == ruleId && s.IsOmitted),
                MissingAnchorCount = 0
            };
        }

        var generated = 0;
        var active = 0;
        var omitted = 0;
        var missing = 0;

        foreach (var acc in _store.Accounts)
        {
            var setting = _settings.FirstOrDefault(s => s.RuleId == ruleId && s.AccountId == acc.Id);
            _events.RemoveAll(e => e.RuleId == ruleId && e.AccountId == acc.Id && e.Status == "Planned");

            if (setting?.IsOmitted == true)
            {
                omitted++;
                continue;
            }

            DateOnly? accRenewal = DateOnly.TryParse(acc.RenewalDate, out var rd) ? rd : null;
            var renewals = _store.Renewals
                .Where(r => r.AccountId == acc.Id)
                .Select(r => (EndDate: DateOnly.TryParse(r.EndDate, out var d) ? d : DateOnly.MinValue, r.Expired))
                .Where(x => x.EndDate != DateOnly.MinValue)
                .ToList();

            var (anchor, _) = CalendarScheduleCalculator.ResolveAnchorDate(
                rule.AnchorSource,
                setting?.CustomAnchorDate,
                accRenewal,
                renewals,
                today);

            if (anchor is not DateOnly anchorDate)
            {
                missing++;
                continue;
            }

            active++;
            var preservedIndices = _events
                .Where(e => e.RuleId == ruleId && e.AccountId == acc.Id && e.Status != "Planned")
                .Select(e => e.OccurrenceIndex)
                .ToHashSet();

            var occurrences = CalendarScheduleCalculator.ComputeOccurrenceDates(
                anchorDate,
                setting?.CustomAnchorDate.HasValue ?? false,
                rule.OffsetDays,
                setting?.StaggerOffsetDays ?? 0,
                rule.CadenceType,
                rule.CustomIntervalDays,
                windowStart,
                windowEnd);

            foreach (var (occIdx, date) in occurrences)
            {
                if (preservedIndices.Contains(occIdx)) continue;
                _events.Add(new MemCalendarEvent
                {
                    Id = Guid.NewGuid(),
                    RuleId = rule.Id,
                    AccountId = acc.Id,
                    Title = CalendarScheduleCalculator.BuildEventTitle(rule.Name, acc.Name),
                    EventType = rule.EventType,
                    ScheduledDate = date,
                    OccurrenceIndex = occIdx,
                    Status = "Planned",
                    IsDateOverridden = setting?.CustomAnchorDate.HasValue ?? false,
                    Notes = rule.Description
                });
                generated++;
            }
        }

        return new CalendarSyncResultDto
        {
            RuleId = rule.Id.ToString(),
            GeneratedCount = generated,
            ActiveAccountsCount = active,
            OmittedAccountsCount = omitted,
            MissingAnchorCount = missing
        };
    }

    private IReadOnlyList<CalendarRuleWithAccountsDto> BuildRulesSnapshot()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return _rules.OrderBy(r => r.Name).Select(rule =>
        {
            var accDtos = _store.Accounts.OrderBy(a => a.Name).Select(acc =>
            {
                var setting = _settings.FirstOrDefault(s => s.RuleId == rule.Id && s.AccountId == acc.Id);
                DateOnly? accRenewal = DateOnly.TryParse(acc.RenewalDate, out var rd) ? rd : null;
                var renewals = _store.Renewals
                    .Where(r => r.AccountId == acc.Id)
                    .Select(r => (EndDate: DateOnly.TryParse(r.EndDate, out var d) ? d : DateOnly.MinValue, r.Expired))
                    .Where(x => x.EndDate != DateOnly.MinValue)
                    .ToList();

                var (anchor, kind) = CalendarScheduleCalculator.ResolveAnchorDate(
                    rule.AnchorSource,
                    setting?.CustomAnchorDate,
                    accRenewal,
                    renewals,
                    today);

                var accEvents = _events.Where(e => e.RuleId == rule.Id && e.AccountId == acc.Id).ToList();
                var nextScheduled = accEvents
                    .Where(e => e.ScheduledDate >= today && (e.Status == "Planned" || e.Status == "Confirmed"))
                    .OrderBy(e => e.ScheduledDate)
                    .Select(e => (DateOnly?)e.ScheduledDate)
                    .FirstOrDefault();

                return new CalendarRuleAccountSettingDto
                {
                    AccountId = acc.Id,
                    AccountName = acc.Name,
                    CustomerType = acc.CustomerType,
                    IsOmitted = setting?.IsOmitted ?? false,
                    CustomAnchorDate = setting?.CustomAnchorDate?.ToString("yyyy-MM-dd"),
                    StaggerOffsetDays = setting?.StaggerOffsetDays ?? 0,
                    SourceAnchorDate = anchor?.ToString("yyyy-MM-dd"),
                    SourceAnchorKind = kind,
                    NextScheduledDate = nextScheduled?.ToString("yyyy-MM-dd"),
                    MissingAnchor = anchor is null && !(setting?.IsOmitted ?? false),
                    PlannedCount = accEvents.Count(e => e.Status == "Planned" || e.Status == "Confirmed")
                };
            }).ToList();

            return new CalendarRuleWithAccountsDto
            {
                Rule = new CalendarScheduleRuleDto
                {
                    Id = rule.Id.ToString(),
                    Name = rule.Name,
                    EventType = rule.EventType,
                    CadenceType = rule.CadenceType,
                    CustomIntervalDays = rule.CustomIntervalDays,
                    AnchorSource = rule.AnchorSource,
                    OffsetDays = rule.OffsetDays,
                    HorizonMonths = rule.HorizonMonths,
                    Description = rule.Description,
                    IsActive = rule.IsActive,
                    CreatedAt = rule.CreatedAt.ToString("O"),
                    UpdatedAt = rule.UpdatedAt.ToString("O")
                },
                Accounts = accDtos
            };
        }).ToList();
    }

    private static CalendarEventDto ToDto(MemCalendarEvent e, string accountName, string? ruleName, string? ownerName) => new()
    {
        Id = e.Id.ToString(),
        RuleId = e.RuleId?.ToString(),
        RuleName = ruleName,
        AccountId = e.AccountId,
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
        OwnerName = ownerName
    };
}
