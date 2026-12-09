using SamSync.Api.Models;

namespace SamSync.Api.Data;

public sealed class NotificationDto
{
    public string Id { get; set; } = string.Empty;
    public string SourceApp { get; set; } = "samsync";
    public string EventType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? DeepLinkUrl { get; set; }
    public bool IsRead { get; set; }
    public string? ReadAt { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
}

public sealed record NotificationPreferencesDto(
    bool InApp = true,
    bool Email = false,
    bool Teams = false,
    bool MorningSummaryEnabled = true);

public sealed record NotificationSummaryDto(
    int UnreadCount,
    int TotalCount);

public sealed record AdminNotificationDispatch(
    string Audience,
    IReadOnlyList<Guid>? RecipientUserIds,
    IReadOnlyList<string>? RecipientRoles,
    string Title,
    string Message,
    string? DeepLinkUrl,
    string? SentByEmail);

public interface ISamSyncRepository
{
    Task<(string DataMode, bool DbConnected)> GetHealthAsync(CancellationToken ct = default);

    Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken ct = default);
    Task<Account> CreateAccountAsync(Account account, string actorEmail, CancellationToken ct = default);
    Task<Account?> UpdateAccountAsync(string id, Account updated, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<AccountRenewal>> GetRenewalsAsync(string? accountId, CancellationToken ct = default);
    Task<AccountRenewal> CreateRenewalAsync(AccountRenewal renewal, string actorEmail, CancellationToken ct = default);
    Task<AccountRenewal?> UpdateRenewalAsync(string id, AccountRenewal updated, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<ConsultancyProject>> GetProjectsAsync(CancellationToken ct = default);
    Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default);
    Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SupportCase>> GetCasesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<BugReport>> GetBugsAsync(CancellationToken ct = default);
    Task<BugReport> CreateBugAsync(BugReport bug, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<FeatureRequest>> GetFeaturesAsync(CancellationToken ct = default);
    Task<FeatureRequest> CreateFeatureAsync(FeatureRequest feature, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default);
    Task<CreateUserResult> CreateUserAsync(CreateUserPayload payload, Guid? actorUserId, CancellationToken ct = default);
    Task<AppUser?> UpdateUserAsync(string id, UpdateUserPayload payload, Guid? actorUserId, CancellationToken ct = default);
    Task<bool> DeleteUserAsync(string id, Guid? actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<TimelineNote>> GetNotesAsync(string? entityType, string? entityId, CancellationToken ct = default);
    Task<TimelineNote> CreateNoteAsync(TimelineNote note, string actorEmail, CancellationToken ct = default);
    Task<bool> DeleteNoteAsync(string id, CancellationToken ct = default);

    Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(Guid? recipientUserId, bool unreadOnly = false, CancellationToken ct = default);
    Task<NotificationSummaryDto> GetNotificationSummaryAsync(Guid? recipientUserId, CancellationToken ct = default);
    Task<bool> MarkNotificationReadAsync(string id, Guid? recipientUserId, CancellationToken ct = default);
    Task<int> MarkAllNotificationsReadAsync(Guid? recipientUserId, CancellationToken ct = default);
    Task<NotificationPreferencesDto> GetNotificationPreferencesAsync(Guid? userId, CancellationToken ct = default);
    Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(Guid? userId, NotificationPreferencesDto preferences, CancellationToken ct = default);
    Task<int> DispatchDirectNotificationsAsync(AdminNotificationDispatch dispatch, CancellationToken ct = default);
}
