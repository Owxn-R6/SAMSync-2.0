using SamSyncOrbit.SharedData;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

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
    bool MorningSummaryEnabled = true,
    // Issue #660: null on a save leaves what is saved. Types is filled in by the API, for the settings list
    IReadOnlyList<string>? MutedTypes = null,
    IReadOnlyList<NotificationType>? Types = null);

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

public enum DocumentMutationStatus
{
    Success,
    NotFound,
    FrozenConflict,
    /// <summary>Issue #137: the document is with a reviewer, so it can't change until it's approved or returned.</summary>
    InReview,
    /// <summary>The document has had a Final version, so it's the record of what was sent and can't be deleted.</summary>
    Issued
}

public sealed record DocumentUpdateResult(
    DocumentMutationStatus Status,
    SamDocument? Document = null,
    Guid? FrozenSnapshotId = null);

public enum ServerMutationStatus
{
    Success,
    NotFound,
    NameTaken,
    AccountNotFound,
    WrongCustomer
}

public sealed record ServerMutationResult(ServerMutationStatus Status, MasterServer? Server = null);

public enum AccountItemMutationStatus
{
    Success,
    NotFound,
    AccountNotFound
}

public sealed record ContactMutationResult(AccountItemMutationStatus Status, AccountContact? Contact = null);

public sealed record AccountProductMutationResult(AccountItemMutationStatus Status, AccountProduct? Product = null);

public enum NoteDeleteResult { NotFound, NotAllowed, Deleted }

public interface ISamSyncRepository
{
    Task<(string DataMode, bool DbConnected)> GetHealthAsync(CancellationToken ct = default);

    /// <summary>Issue #403: runs a bulk update in one transaction, committed only when <paramref name="work"/> returns true.</summary>
    Task<bool> InTransactionAsync(Func<Task<bool>> work, CancellationToken ct = default);
    /// <summary>Issue #403: one audit row per record a bulk update changed, written inside its transaction.</summary>
    Task AuditBulkUpdateAsync(string recordType, string id, object diff, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken ct = default);
    Task<Account> CreateAccountAsync(Account account, string actorEmail, CancellationToken ct = default);
    Task<Account?> UpdateAccountAsync(string id, Account updated, string actorEmail, CancellationToken ct = default);
    /// <summary>The account manager names in use, sorted, for the type-ahead (db/099 keeps the list itself).</summary>
    Task<IReadOnlyList<string>> GetAccountManagersAsync(CancellationToken ct = default);
    /// <summary>Issue #535: the ITXM Specialist names in use, sorted, for the type-ahead (db/108 keeps the list itself).</summary>
    Task<IReadOnlyList<string>> GetItxmSpecialistsAsync(CancellationToken ct = default);
    /// <summary>Every spell a customer was HOT, newest first (db/028).</summary>
    Task<IReadOnlyList<HotCustomerPeriod>> GetHotHistoryAsync(CancellationToken ct = default);
    Task<IReadOnlyList<HotCustomerPeriod>> GetAccountHotHistoryAsync(string accountId, CancellationToken ct = default);
    /// <summary>Issue #488: the values each admin-edited dropdown list offers now, in order (OptionLists).</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetOptionListsAsync(CancellationToken ct = default);
    Task<bool> DeleteAccountAsync(string id, string actorEmail, CancellationToken ct = default);
    /// <summary>
    /// Marks the account as retired (the customer left the service) or reinstates it. Everything on the account
    /// is kept for reporting. Null when there's no such account.
    /// </summary>
    Task<Account?> SetAccountRetiredAsync(string id, bool retired, string? reason, string actorEmail, CancellationToken ct = default);
    /// <summary>ORBIT's technical health and engagement for an account, as ORBIT saved them. Null when there's no such account.</summary>
    Task<OrbitIndicators?> GetOrbitIndicatorsAsync(string accountId, CancellationToken ct = default);
    /// <summary>What ORBIT has saved for every customer, in one read. Empty when ORBIT's data can't be read here.</summary>
    Task<IReadOnlyList<OrbitIndicatorRow>> GetOrbitIndicatorRowsAsync(CancellationToken ct = default);
    /// <summary>The account's latest Snow Atlas reading, or null when there's no such account.</summary>
    Task<SnowAtlasSummary?> GetSnowAtlasAsync(string accountId, CancellationToken ct = default);
    /// <summary>The account's latest Snow License Manager (SLM / SPE) reading, or null when there's no such account.</summary>
    Task<SnowSlmSummary?> GetSnowSlmAsync(string accountId, CancellationToken ct = default);
    /// <summary>A shared.app_settings value (edited in the admin console), or null when unset or there's no database.</summary>
    Task<string?> GetAppSettingAsync(string key, CancellationToken ct = default);

    Task<IReadOnlyList<AccountRenewal>> GetRenewalsAsync(string? accountId, CancellationToken ct = default);
    /// <summary>The services a renewal can be for.</summary>
    Task<IReadOnlyList<ServiceOption>> GetServicesAsync(CancellationToken ct = default);
    Task<AccountRenewal> CreateRenewalAsync(AccountRenewal renewal, string actorEmail, CancellationToken ct = default);
    Task<AccountRenewal?> UpdateRenewalAsync(string id, AccountRenewal updated, string actorEmail, CancellationToken ct = default);
    Task<bool> DeleteRenewalAsync(string id, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<ConsultancyProject>> GetProjectsAsync(CancellationToken ct = default);
    Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default);
    Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default);
    Task<bool> DeleteProjectAsync(string id, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default);
    Task<ConsultancyTask> CreateTaskAsync(ConsultancyTask task, string actorEmail, CancellationToken ct = default);
    Task<ConsultancyTask?> UpdateTaskAsync(string id, ConsultancyTask updated, string actorEmail, CancellationToken ct = default);
    /// <summary>Somebody says a task flagged by a new SOW version still applies.</summary>
    Task<ConsultancyTask?> ConfirmTaskAsync(string id, string actorEmail, CancellationToken ct = default);
    Task<bool> DeleteTaskAsync(string id, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default);
    Task<SamDocument> CreateDocumentAsync(SamDocument document, string actorEmail, CancellationToken ct = default);
    Task<DocumentUpdateResult> UpdateDocumentAsync(string id, SamDocument updated, string actorEmail, CancellationToken ct = default);
    Task<DocumentMutationStatus> DeleteDocumentAsync(string id, string actorEmail, CancellationToken ct = default);
    /// <summary>Issue #434: the case requests for a health check's advice. Null when there's no such document.</summary>
    Task<AdviceCases?> GetAdviceCasesAsync(string documentId, CancellationToken ct = default);
    /// <summary>Issue #434: keeps a ServiceNow case request for one advice item, as ORBIT does. Nothing is sent.</summary>
    Task<AdviceCaseResult> RaiseAdviceCaseAsync(string documentId, string recommendationId, AdviceCaseRequest request, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default);
    Task<MasterServer?> GetServerAsync(string id, CancellationToken ct = default);
    /// <summary>The last 30 days of check-ins, one entry per day that had any.</summary>
    Task<IReadOnlyList<ServerHistoryDay>> GetServerHistoryAsync(string id, CancellationToken ct = default);
    /// <summary>The servers that can count for this account: its own, linked ones and its shared SPE environment's.</summary>
    Task<IReadOnlyList<MasterServer>> GetAccountServersAsync(Account account, CancellationToken ct = default);
    Task<ServerMutationResult> CreateServerAsync(MasterServer server, string actorEmail, CancellationToken ct = default);
    Task<ServerMutationResult> UpdateServerAsync(string id, MasterServer updated, string actorEmail, CancellationToken ct = default);
    /// <summary>False when there is no such server. Its check-ins and customer links go with it.</summary>
    Task<bool> DeleteServerAsync(string id, string actorEmail, CancellationToken ct = default);
    /// <summary>Saves a server monitor's new sign-in and removes the server's old one.</summary>
    Task ReplaceMonitorClientAsync(SharedApiClient client, string actorEmail, CancellationToken ct = default);
    /// <summary>Notes why a heartbeat was refused on the server it names, if there is one.</summary>
    Task RecordHeartbeatRejectionAsync(ServerHeartbeatRequest heartbeat, string reason, CancellationToken ct = default);
    Task<ServerMutationResult> RecordServerHeartbeatAsync(ServerHeartbeatRequest heartbeat, CancellationToken ct = default);
    Task<EstateHealthResponse> GetEstateHealthAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AccountContact>> GetContactsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AccountContact>> GetAccountContactsAsync(string accountId, CancellationToken ct = default);
    Task<ContactMutationResult> CreateContactAsync(AccountContact contact, string actorEmail, CancellationToken ct = default);
    Task<ContactMutationResult> UpdateContactAsync(string id, AccountContact updated, string actorEmail, CancellationToken ct = default);
    Task<bool> RemoveContactAsync(string id, string? reason, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<AccountProduct>> GetAccountProductsAsync(CancellationToken ct = default);
    Task<AccountProductMutationResult> CreateAccountProductAsync(AccountProduct product, string actorEmail, CancellationToken ct = default);
    Task<AccountProductMutationResult> UpdateAccountProductAsync(string id, AccountProduct updated, string actorEmail, CancellationToken ct = default);
    Task<AccountProductMutationResult> EndAccountProductAsync(string id, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<SupportCase>> GetCasesAsync(int? closedSinceDays = null, string? accountId = null, CancellationToken ct = default);
    Task<SupportCase?> GetCaseAsync(string id, CancellationToken ct = default);
    Task<SupportCase> CreateCaseAsync(SupportCase supportCase, string actorEmail, CancellationToken ct = default);
    Task<SupportCase?> UpdateCaseAsync(string id, SupportCase updated, string actorEmail, CancellationToken ct = default);
    Task<bool> DeleteCaseAsync(string id, string actorEmail, CancellationToken ct = default);
    /// <summary>Issue #141: queues a new AI summary of a ServiceNow case.</summary>
    /// <summary>Issue #21: stores the ServiceNow "raise case" request for a case. Nothing is sent.</summary>
    Task<ServiceNowPreviewResult> RaiseCaseInServiceNowAsync(string id, CancellationToken ct = default);
    /// <summary>Issue #703: the daily AI spend limit is reached, so no summary is made until tomorrow.</summary>
    Task<bool> IsAiPausedAsync(CancellationToken ct = default);
    Task<SummaryRequestResult> RequestCaseSummaryAsync(string id, string actorEmail, CancellationToken ct = default);
    /// <summary>Issue #484: link a vendor case and a customer case by hand, or unlink them. Either may be given first. Audited; nothing is sent anywhere.</summary>
    Task<SummaryRequestResult> SetVendorCaseLinkAsync(string id, string otherId, bool linked, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default);
    Task<ServiceNowAccountMapping> CreateMappingAsync(ServiceNowAccountMapping mapping, string actorEmail, CancellationToken ct = default);
    Task<ServiceNowAccountMapping?> UpdateMappingAsync(string id, ServiceNowAccountMapping updated, string actorEmail, CancellationToken ct = default);
    Task<bool> DeleteMappingAsync(string id, string actorEmail, CancellationToken ct = default);

    Task<PageStudioStateDto> GetPageStudioAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default);

    /// <summary>Issue #181: a change counter per list the app reloads, so it only fetches lists that changed. Null when unknown.</summary>
    Task<IReadOnlyDictionary<string, long>?> GetDataVersionsAsync(CancellationToken ct = default);

    /// <summary>entityIds: the records whose notes to return (issue #181: loaded per record); every record when null.</summary>
    Task<IReadOnlyList<TimelineNote>> GetNotesAsync(string? entityType, IReadOnlyCollection<string>? entityIds, CancellationToken ct = default);
    Task<TimelineNote> CreateNoteAsync(TimelineNote note, string actorEmail, CancellationToken ct = default);
    Task<NoteDeleteResult> DeleteNoteAsync(string id, string actorEmail, bool canDeleteAny, CancellationToken ct = default);

    /// <summary>Newest first. followUpDueBy (yyyy-MM-dd) keeps only open follow-ups due on or before that day.</summary>
    Task<IReadOnlyList<AccountActivity>> GetActivitiesAsync(string? accountId, string? followUpDueBy, CancellationToken ct = default);
    /// <summary>Account id to the date of its latest activity.</summary>
    Task<IReadOnlyDictionary<string, string>> GetLastTouchAsync(CancellationToken ct = default);
    /// <summary>Null when the account doesn't exist.</summary>
    Task<AccountActivity?> CreateActivityAsync(AccountActivity activity, string actorEmail, CancellationToken ct = default);
    Task<AccountActivity?> UpdateActivityAsync(string id, AccountActivity activity, string actorEmail, CancellationToken ct = default);
    Task<AccountActivity?> GetActivityAsync(string id, CancellationToken ct = default);
    Task<bool> DeleteActivityAsync(string id, string actorEmail, CancellationToken ct = default);

    Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(Guid? recipientUserId, bool unreadOnly = false, CancellationToken ct = default);
    Task<NotificationSummaryDto> GetNotificationSummaryAsync(Guid? recipientUserId, CancellationToken ct = default);
    /// <summary>What the stream watches: the unread count and the newest notification, in one query.</summary>
    Task<(int Unread, string? LatestId)> GetNotificationStateAsync(Guid? recipientUserId, CancellationToken ct = default);
    Task<bool> MarkNotificationReadAsync(string id, Guid? recipientUserId, CancellationToken ct = default);
    Task<int> MarkAllNotificationsReadAsync(Guid? recipientUserId, CancellationToken ct = default);
    Task<NotificationPreferencesDto> GetNotificationPreferencesAsync(Guid? userId, CancellationToken ct = default);
    Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(Guid? userId, NotificationPreferencesDto preferences, CancellationToken ct = default);
    Task<int> DispatchDirectNotificationsAsync(AdminNotificationDispatch dispatch, CancellationToken ct = default);

    Task<IReadOnlyList<CustomReportDto>> GetCustomReportsAsync(Guid? actorUserId, string actorEmail, bool isElevated, CancellationToken ct = default);
    Task<CustomReportDto> CreateCustomReportAsync(SaveCustomReportRequest req, Guid? actorUserId, string actorEmail, string actorName, CancellationToken ct = default);
    Task<CustomReportMutationResult> UpdateCustomReportAsync(string id, SaveCustomReportRequest req, Guid? actorUserId, string actorEmail, string actorName, bool isElevated, CancellationToken ct = default);
    Task<CustomReportMutationStatus> DeleteCustomReportAsync(string id, Guid? actorUserId, string actorEmail, bool isElevated, CancellationToken ct = default);
}

public enum CustomReportMutationStatus
{
    Success,
    NotFound,
    Forbidden
}

public sealed record CustomReportMutationResult(CustomReportMutationStatus Status, CustomReportDto? Report = null);
