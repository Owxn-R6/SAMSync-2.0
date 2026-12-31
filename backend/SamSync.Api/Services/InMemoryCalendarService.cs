using SamSyncOrbit.SharedData;
using SamSync.Api.Data;
using SamSync.Api.Models;

namespace SamSync.Api.Services;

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
        public DateTimeOffset? StartsAt { get; set; }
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
                    Title = $"{acc.Name} — Customer Renewal",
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
                ?? throw new ArgumentException($"Customer '{request.AccountId}' was not found.");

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
                Notes = request.Notes?.Trim() ?? string.Empty,
                StartsAt = CalendarScheduleCalculator.StartFrom(request.StartTime, scheduledDate)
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
                    entity.StartsAt = CalendarScheduleCalculator.StartFrom(UkTime.Clock(entity.StartsAt), newDate);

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

            if (request.StartTime is not null) entity.StartsAt = CalendarScheduleCalculator.StartFrom(request.StartTime, entity.ScheduledDate);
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

        var today = LondonClock.Today();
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
            _events.RemoveAll(e => e.RuleId == ruleId && e.AccountId == acc.Id && e.Status == "Planned" && (e.ScheduledDate >= today || setting?.IsOmitted == true));
            if (acc.IsRetired) continue;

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
            var kept = _events
                .Where(e => e.RuleId == ruleId && e.AccountId == acc.Id)
                .Select(e => e.ScheduledDate)
                .ToList();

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
                if (CalendarScheduleCalculator.IsAlreadyThere(date, kept, rule.CadenceType, rule.CustomIntervalDays)) continue;
                // KEEP IN STEP: PostgresCalendarRulePlanner
                if (occIdx < 0 && date < today) continue;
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
        var today = LondonClock.Today();
        return _rules.OrderBy(r => r.Name).Select(rule =>
        {
            var accDtos = _store.Accounts.Where(a => !a.IsRetired).OrderBy(a => a.Name).Select(acc =>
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
        OwnerName = ownerName,
        StartTime = UkTime.Clock(e.StartsAt)
    };
}
