namespace SamSync.Api.Models;

public sealed class CalendarEventDto
{
    public string Id { get; set; } = string.Empty;
    public string? RuleId { get; set; }
    public string? RuleName { get; set; }
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string ScheduledDate { get; set; } = string.Empty;
    public int OccurrenceIndex { get; set; }
    public string Status { get; set; } = "Planned";
    public bool IsDateOverridden { get; set; }
    public bool CanReschedule { get; set; }
    public bool CascadeSupported { get; set; }
    public string? LinkUrl { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string? OwnerName { get; set; }
    public bool? Expired { get; set; }
    public bool? NoticeServed { get; set; }
    public int? LicenseCount { get; set; }
    public string? BillingSchedule { get; set; }
    public string? WorkType { get; set; }
    /// <summary>UK time, HH:mm. Null until somebody books it.</summary>
    public string? StartTime { get; set; }
    public int? DurationMinutes { get; set; }
    public string? Attendees { get; set; }
    /// <summary>The link to join the online meeting.</summary>
    public string? JoinUrl { get; set; }
}

public sealed class CreateCalendarEventRequest
{
    public string AccountId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string EventType { get; set; } = "Custom";
    public string ScheduledDate { get; set; } = string.Empty;
    public string Status { get; set; } = "Planned";
    public string Notes { get; set; } = string.Empty;
    /// <summary>UK time, HH:mm. Leave empty for no time.</summary>
    public string? StartTime { get; set; }
}

public sealed class UpdateCalendarEventRequest
{
    public string? Title { get; set; }
    public string? ScheduledDate { get; set; }
    public string? Status { get; set; }
    public string? Notes { get; set; }
    /// <summary>UK time, HH:mm. Null leaves it as it is; empty takes it off.</summary>
    public string? StartTime { get; set; }
    public bool CascadeFuture { get; set; } = true;
}

public sealed class RescheduleResultDto
{
    public CalendarEventDto UpdatedEvent { get; set; } = new();
    public int CascadedCount { get; set; }
    public int DeltaDays { get; set; }
}

public sealed class CalendarScheduleRuleDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string EventType { get; set; } = "Healthcheck";
    public string CadenceType { get; set; } = "Annual";
    public int? CustomIntervalDays { get; set; }
    public string AnchorSource { get; set; } = "RenewalDate";
    public int OffsetDays { get; set; }
    public int HorizonMonths { get; set; } = 24;
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class UpsertCalendarRuleRequest
{
    public string Name { get; set; } = string.Empty;
    public string EventType { get; set; } = "Healthcheck";
    public string CadenceType { get; set; } = "Annual";
    public int? CustomIntervalDays { get; set; }
    public string AnchorSource { get; set; } = "RenewalDate";
    public int OffsetDays { get; set; }
    public int HorizonMonths { get; set; } = 24;
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public bool AutoGenerate { get; set; } = true;
}

public sealed class CalendarRuleAccountSettingDto
{
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string CustomerType { get; set; } = "Platform";
    public bool IsOmitted { get; set; }
    public string? CustomAnchorDate { get; set; }
    public int StaggerOffsetDays { get; set; }
    public string? SourceAnchorDate { get; set; }
    public string? SourceAnchorKind { get; set; }
    public string? NextScheduledDate { get; set; }
    public bool MissingAnchor { get; set; }
    public int PlannedCount { get; set; }
}

public sealed class UpdateRuleAccountSettingRequest
{
    public bool IsOmitted { get; set; }
    public string? CustomAnchorDate { get; set; }
    public int StaggerOffsetDays { get; set; }
    public bool Regenerate { get; set; } = true;
}

public sealed class CalendarRuleWithAccountsDto
{
    public CalendarScheduleRuleDto Rule { get; set; } = new();
    public IReadOnlyList<CalendarRuleAccountSettingDto> Accounts { get; set; } = [];
}

public sealed class CalendarSyncResultDto
{
    public string RuleId { get; set; } = string.Empty;
    public int GeneratedCount { get; set; }
    public int ActiveAccountsCount { get; set; }
    public int OmittedAccountsCount { get; set; }
    public int MissingAnchorCount { get; set; }
}
