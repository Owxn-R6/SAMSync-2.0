using SamSync.Api.Models;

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
