namespace SamSync.Api.Models;

public sealed class Account
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string CustomerType { get; set; } = "Platform";
    public string Platform { get; set; } = string.Empty;
    public string PlatformLocation { get; set; } = string.Empty;
    public bool IsManagedService { get; set; }
    public string? ManagedServiceType { get; set; }
    public string? RenewalDate { get; set; }
    public int DeviceCount { get; set; }
    public string? ServiceNowId { get; set; }
    public bool IsHotCustomer { get; set; }
    public string? HotEscalationLevel { get; set; }
    public string SamSupportOwner { get; set; } = string.Empty;
    public string IntelligenceAnalyst { get; set; } = string.Empty;
    public string ItxmSpecialist { get; set; } = string.Empty;
    public string AccountManager { get; set; } = string.Empty;
    public string BillingSchedule { get; set; } = string.Empty;
    public string Vendors { get; set; } = string.Empty;
}

public sealed class AccountProduct
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string ProductSet { get; set; } = string.Empty;
    public string ProductVendor { get; set; } = string.Empty;
    public string OrderReference { get; set; } = string.Empty;
    public string Schedule { get; set; } = string.Empty;
    public string? RenewalId { get; set; }
    public bool PassedAggregationTest { get; set; }
    public bool PassedPortalTest { get; set; }
}

public sealed class AccountRenewal
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string BillingSchedule { get; set; } = string.Empty;
    public string DealLength { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public int LicenseCount { get; set; }
    public bool Expired { get; set; }
    public bool NoticeServed { get; set; }
    public string Note { get; set; } = string.Empty;
    public List<string> ApplicableProductIds { get; set; } = [];
}

public sealed class ConsultancyProject
{
    public string Id { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Consultant { get; set; } = string.Empty;
    public string Status { get; set; } = "New";
    public string WorkType { get; set; } = "Healthcheck";
    public int EstimatedHours { get; set; }
    public bool Chargeable { get; set; }
    public bool Invoiced { get; set; }
    public decimal Revenue { get; set; }
    public decimal GrossProfit { get; set; }
    public string OrderReference { get; set; } = string.Empty;
    public string PurchaseOrderReference { get; set; } = string.Empty;
    public string StatementOfWorkName { get; set; } = string.Empty;
    public string BookedDate { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class ConsultancyTask
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string TaskName { get; set; } = string.Empty;
    public string Status { get; set; } = "New";
    public int EstimatedHours { get; set; }
    public string BookedDate { get; set; } = string.Empty;
    public string AssignedTo { get; set; } = string.Empty;
}

public sealed class DocumentSections
{
    public bool IncludeSignOff { get; set; }
    public bool IncludePlatformOverview { get; set; }
    public bool IncludeServerSpecs { get; set; }
    public bool IncludeAgents { get; set; }
    public bool IncludeConnectors { get; set; }
    public bool IncludeAdDiscovery { get; set; }
    public bool IncludeQuarantine { get; set; }
    public bool IncludeCompliance { get; set; }
    public bool IncludeCustomFields { get; set; }
    public bool IncludeCloudMetering { get; set; }
    public bool IncludeRecommendations { get; set; }
    public bool IncludeOracleSettings { get; set; }
}

public sealed class SamDocument
{
    public string Id { get; set; } = string.Empty;
    public string DocumentName { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string Consultant { get; set; } = string.Empty;
    public string DocumentDate { get; set; } = string.Empty;
    public string Status { get; set; } = "Draft";
    public string Format { get; set; } = "Classic Snow Healthcheck";
    public decimal DaysInBusinessHours { get; set; }
    public decimal DaysOutOfHours { get; set; }
    public decimal TotalConsultancyDays => DaysInBusinessHours + DaysOutOfHours;
    public string PortalUrl { get; set; } = string.Empty;
    public string PortalAuthMethod { get; set; } = "SSO";
    public int InventoriedDevices { get; set; }
    public int CompliantApplications { get; set; }
    public DocumentSections Sections { get; set; } = new();
}

public sealed class ServerDrive
{
    public string DriveName { get; set; } = string.Empty;
    public int TotalGb { get; set; }
    public int FreeGb { get; set; }
}

public sealed class ServerService
{
    public string ServiceName { get; set; } = string.Empty;
    public string Status { get; set; } = "Running";
}

public sealed class ServerAutomation
{
    public string AutomationName { get; set; } = string.Empty;
    public string LastRunStatus { get; set; } = "Success";
    public string LastRunTime { get; set; } = string.Empty;
}

public sealed class MasterServer
{
    public string Id { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Owner { get; set; } = "Softcat Owned";
    public string Purpose { get; set; } = "SLM";
    public string ApplicationVersion { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string CpuSpec { get; set; } = string.Empty;
    public int RamGb { get; set; }
    public string BackupMethod { get; set; } = "Druva";
    public string HardwareSpecStatus { get; set; } = "Green";
    public string ApplicationVersionStatus { get; set; } = "Green";
    public int CpuUsagePercent { get; set; }
    public double RamUsageGb { get; set; }
    public List<ServerDrive> Drives { get; set; } = [];
    public List<ServerService> Services { get; set; } = [];
    public List<ServerAutomation> Automations { get; set; } = [];
}

public sealed class BugReport
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Repeatable { get; set; }
    public string Severity { get; set; } = "Medium";
    public string CreatedBy { get; set; } = string.Empty;
    public string CreatedOn { get; set; } = string.Empty;
}

public sealed class FeatureRequest
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Priority { get; set; } = "Medium";
    public string RequestedBy { get; set; } = string.Empty;
    public string CreatedOn { get; set; } = string.Empty;
}

public sealed class SupportCase
{
    public string Id { get; set; } = string.Empty;
    public string CaseNumber { get; set; } = string.Empty;
    public string ServiceNowId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string AssignedUser { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public string Priority { get; set; } = "P3";
    public string State { get; set; } = "Open";
    public string ShortDescription { get; set; } = string.Empty;
    public string OpenedAt { get; set; } = string.Empty;
}

public sealed class ServiceNowAccountMapping
{
    public string Id { get; set; } = string.Empty;
    public string ServiceNowAccountName { get; set; } = string.Empty;
    public string ServiceNowId { get; set; } = string.Empty;
    public string? MappedAccountId { get; set; }
    public string? MappedAccountName { get; set; }
    public string Status { get; set; } = "Pending";
    public string FirstSeen { get; set; } = string.Empty;
    public string LastSeen { get; set; } = string.Empty;
}

public sealed class AppUser
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = "ReadOnly";
    public string? TeamName { get; set; }
    public string? Specialties { get; set; }
    public string? ServiceNowId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record CreateUserPayload(
    string FullName,
    string Email,
    string Role,
    string? TeamName,
    string? Specialties,
    string? ServiceNowId,
    bool IsActive = true,
    string? TemporaryPassword = null,
    bool MustChangePassword = true);

public sealed record UpdateUserPayload(
    string FullName,
    string Email,
    string Role,
    string? TeamName,
    string? Specialties,
    string? ServiceNowId,
    bool IsActive);

public sealed record CreateUserResult(AppUser User, string TemporaryPassword);

public sealed record ImpersonationLogEntry(
    string Id,
    string Action,
    string ImpersonationSessionId,
    string AdminUserId,
    string AdminFullName,
    string AdminEmail,
    string TargetUserId,
    string TargetFullName,
    string TargetEmail,
    string TargetRole,
    string? Reason,
    string? StopReason,
    string OccurredAt);

public sealed class PageOverride
{
    public string RoutePath { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string CustomHtml { get; set; } = string.Empty;
    public string UpdatedBy { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class CustomPage
{
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string HtmlContent { get; set; } = string.Empty;
    public string UpdatedBy { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class NoteAttachment
{
    public string Id { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string ContentType { get; set; } = "application/octet-stream";
    public string DataUrl { get; set; } = string.Empty;
}

public sealed class TimelineNote
{
    public string Id { get; set; } = string.Empty;
    public string EntityType { get; set; } = "Account";
    public string EntityId { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string AuthorRole { get; set; } = "ReadOnly";
    public string Body { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public List<NoteAttachment> Attachments { get; set; } = [];
}

public sealed record PageStudioStateDto(
    Dictionary<string, PageOverride> Overrides,
    List<CustomPage> CustomPages);

public sealed record SaveApiClientPayload(
    string Name,
    string? Description,
    Dictionary<string, string>? Permissions,
    bool IsActive = true,
    string? ExpiresAt = null);

public sealed record ApiClientSummary(
    string Id,
    string Name,
    string Description,
    string ClientId,
    string SecretPrefix,
    Dictionary<string, string> Permissions,
    List<string> Scopes,
    bool IsActive,
    string? ExpiresAt,
    string? LastUsedAt,
    string? LastUsedIp,
    string CreatedByEmail,
    string CreatedAt,
    string UpdatedAt);

public sealed record ApiClientSecretResult(
    ApiClientSummary Client,
    string ClientId,
    string ClientSecret);
