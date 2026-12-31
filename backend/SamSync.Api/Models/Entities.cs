using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

using SamSyncOrbit.SharedData;

namespace SamSync.Api.Models;

/// <summary>One of a customer's platforms. <see cref="Location"/> is "" for none.</summary>
public sealed record AccountPlatform(string Platform, string? Location, bool IsMain);

public static class AccountPlatforms
{
    /// <summary>Every platform a customer has, the main one (the Platform and PlatformLocation fields) first.</summary>
    public static List<AccountPlatform> AllPlatforms(this Account a)
    {
        var location = a.PlatformLocation ?? "";
        var others = (a.Platforms ?? []).Where(p => !p.IsMain && !(p.Platform == a.Platform && (p.Location ?? "") == location))
            .Select(p => p with { Location = p.Location ?? "" });
        return string.IsNullOrEmpty(a.Platform) ? [.. others] : [new(a.Platform, location, true), .. others];
    }

    public static bool IsOnSpe(this Account a, string? environment) =>
        a.AllPlatforms().Any(p => string.Equals(p.Platform, "SPE", StringComparison.OrdinalIgnoreCase) && p.Location == environment);

    public static IEnumerable<string> SpeEnvironmentsOf(this Account a) =>
        a.AllPlatforms().Where(p => string.Equals(p.Platform, "SPE", StringComparison.OrdinalIgnoreCase) && p.Location!.Length > 0).Select(p => p.Location!);

    public static bool SameAs(this IEnumerable<AccountPlatform> a, IEnumerable<AccountPlatform> b) =>
        a.Select(p => (p.Platform, p.Location ?? "", p.IsMain)).Order().SequenceEqual(b.Select(p => (p.Platform, p.Location ?? "", p.IsMain)).Order());

    /// <summary>
    /// A save that changes the list takes Platform and PlatformLocation from its main row. A list sent back as it was (or not
    /// sent) leaves those two fields to say what the main platform is, so callers that only know them still work.
    /// </summary>
    public static void ApplyMain(this Account account, Account? existing)
    {
        if (account.Platforms is null) return;
        account.Platforms = account.Platforms.Select(p => new AccountPlatform(p.Platform?.Trim() ?? "", p.Location?.Trim() ?? "", p.IsMain)).ToList();
        if (existing is null ? account.Platforms.Count == 0 : account.Platforms.SameAs(existing.AllPlatforms())) return;
        var main = account.Platforms.FirstOrDefault(p => p.IsMain);
        account.Platform = main?.Platform ?? "";
        account.PlatformLocation = main?.Location ?? "";
    }
}

public sealed class Account
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string CustomerType { get; set; } = "Platform";
    public string Platform { get; set; } = string.Empty;
    public string PlatformLocation { get; set; } = string.Empty;
    /// <summary>Every platform, the main one first. Null on a save leaves the others as they are.</summary>
    public List<AccountPlatform>? Platforms { get; set; }
    public bool IsManagedService { get; set; }
    public string? ManagedServiceType { get; set; }
    /// <summary>Issue #547: the id of the managed service's SLA policy (GET /api/accounts/sla-policies), empty for the escalation rule's limits.</summary>
    public string SlaPolicyId { get; set; } = string.Empty;
    /// <summary>Issue #556: the parent account's id, or "" (see AccountHierarchy for the rules).</summary>
    public string ParentAccountId { get; set; } = string.Empty;
    public string? RenewalDate { get; set; }
    /// <summary>Empty until someone fills it in (issue #435).</summary>
    public int? DeviceCount { get; set; }
    /// <summary>Read-only. 'SnowAtlas' when the count was filled from Snow Atlas, empty when typed by hand.</summary>
    public string? DeviceCountSource { get; set; }
    /// <summary>Read-only. When the count was last set (ISO 8601): the Snow Atlas reading's date, or the hand edit's.</summary>
    public string? DeviceCountSetAt { get; set; }
    public string? ServiceNowId { get; set; }
    public bool IsHotCustomer { get; set; }
    public string? HotEscalationLevel { get; set; }
    /// <summary>When the current HOT spell started (ISO 8601), empty when not HOT or not recorded. Editable while HOT.</summary>
    public string? HotSince { get; set; }
    /// <summary>Why the customer is HOT: required when making them HOT, editable while HOT.</summary>
    public string? HotReason { get; set; }
    /// <summary>Only sent when removing HOT: how the issue was resolved. Never returned.</summary>
    public string? HotResolution { get; set; }
    // Issue #486: the people are users, set by id. Each name is read-only: the user's, or a name from before db/098
    // that matched no user (kept, and listed on the Data quality page, until someone picks a user).
    public string SamSupportOwner { get; set; } = string.Empty;
    public string SamSupportOwnerUserId { get; set; } = string.Empty;
    public string IntelligenceAnalyst { get; set; } = string.Empty;
    public string IntelligenceAnalystUserId { get; set; } = string.Empty;
    public string L3Escalation { get; set; } = string.Empty;
    public string L3EscalationUserId { get; set; } = string.Empty;
    /// <summary>Issue #535: a typed name, not a user, kept in step with the names in use (db/108).</summary>
    public string ItxmSpecialist { get; set; } = string.Empty;
    public string AccountManager { get; set; } = string.Empty;
    /// <summary>Read-only. When the account manager was last set by hand in SAMSync or ORBIT (ISO 8601); the ServiceNow sync then leaves it alone.</summary>
    public string? AccountManagerSetLocallyAt { get; set; }
    /// <summary>Read-only. The Customer Journey (CJT) contact's name, set in ORBIT.</summary>
    public string? CjtContact { get; set; }
    public string BillingSchedule { get; set; } = string.Empty;
    public string Vendors { get; set; } = string.Empty;

    // Retirement is read-only here: it only changes through POST /api/accounts/{id}/retire and /reinstate.
    public bool IsRetired { get; set; }
    public string? RetiredAt { get; set; }
    public string? RetiredBy { get; set; }
    public string? RetiredReason { get; set; }
}

/// <summary>Body of POST /api/accounts/{id}/retire.</summary>
public sealed class RetireAccountRequest
{
    public string? Reason { get; set; }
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
    public string TestingNote { get; set; } = string.Empty;
    /// <summary>Read-only. 'SnowAtlas' for a product made from a Snow Atlas licence, empty when added by hand.</summary>
    public string? Source { get; set; }
    /// <summary>Read-only. When the licence stopped appearing in Snow Atlas (ISO 8601).</summary>
    public string? EndedAt { get; set; }
}

/// <summary>A customer contact, shown on the account and in a document's Users tab.</summary>
public sealed class AccountContact
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string ApplicationUsername { get; set; } = string.Empty;
    public string ApplicationRole { get; set; } = string.Empty;
    public string AccountPermission { get; set; } = "User";
    public string InviteDate { get; set; } = string.Empty;
    public string LastActivityDate { get; set; } = string.Empty;
    /// <summary>Read-only: true when the contact hasn't been active for 90 days.</summary>
    public bool FlagOnHealthcheck { get; set; }
    public bool IsLeadContact { get; set; }
    public string? ServiceNowId { get; set; }
    /// <summary>One of AccountItemValidation.StakeholderRoles, or "" when not mapped (issue #180).</summary>
    public string StakeholderRole { get; set; } = string.Empty;
    /// <summary>"High", "Medium", "Low" or "".</summary>
    public string Influence { get; set; } = string.Empty;
    /// <summary>Issue #556: the id of the contact on the same account this one reports to, or "".</summary>
    public string ReportsToContactId { get; set; } = string.Empty;
    /// <summary>Read-only: "Main", "Backup" or "" (see ContactRoles). Worked out when contacts are read; never saved.</summary>
    public string ContactRole { get; set; } = string.Empty;
    /// <summary>Read-only: the latest activity logged with this contact (yyyy-MM-dd), or "" (issue #180).</summary>
    public string LastSpokeTo { get; set; } = string.Empty;
}

/// <summary>One of our services, for picking what a customer bought. An admin sets them up in ORBIT.</summary>
public sealed record ServiceOption(string Id, string Name, string IfSilent, int? NoticeAmount, string NoticeUnit, int ReviewMonths);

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
    /// <summary>When notice was served, as a UTC time, or empty when not served or served before this was recorded. Read-only.</summary>
    public string NoticeServedAt { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    /// <summary>Issue #136: the accountable SAMSync user (their id), or empty.</summary>
    public string OwnerUserId { get; set; } = string.Empty;
    /// <summary>The owner's name. Read-only.</summary>
    public string OwnerName { get; set; } = string.Empty;
    public string NextAction { get; set; } = string.Empty;
    /// <summary>yyyy-MM-dd, or empty.</summary>
    public string NextActionDue { get; set; } = string.Empty;
    /// <summary>Open, Renewed, At risk, Lost or Deferred.</summary>
    public string Outcome { get; set; } = "Open";

    // What they bought and what they've said. ORBIT records these too, so on an edit null means "leave as saved" and empty clears it
    /// <summary>The service they bought (see GET /api/renewals/services), or empty.</summary>
    public string? ServiceId { get; set; }
    /// <summary>When we told them it's ending: yyyy-MM-dd, or empty.</summary>
    public string? ToldOn { get; set; }
    /// <summary>Staying, Leaving, Not sure, or empty.</summary>
    public string? Answer { get; set; }
    /// <summary>When they answered: yyyy-MM-dd, or empty. Read-only: set the day the answer changes.</summary>
    public string? AnsweredOn { get; set; }
    /// <summary>The last day they can decide, from their service's notice, or empty. Read-only.</summary>
    public string DecideBy { get; set; } = string.Empty;
    /// <summary>Issue #549: what the renewal is worth in pounds, or null when nobody has said. Only finance roles see or change it.</summary>
    public decimal? RenewalValue { get; set; }

    /// <summary>One of the customer's own licences (Microsoft, Adobe and so on), read by a connector: not a contract with us. Read-only.</summary>
    public bool FromConnector { get; set; }

    /// <summary>A copy without the value, for someone who may not see it. The lists are shared, not copied: nobody changes them.</summary>
    public AccountRenewal WithoutValue() { var copy = (AccountRenewal)MemberwiseClone(); copy.RenewalValue = null; return copy; }

    // Both lists remember whether they were sent: on an edit, a missing or null list means "leave as saved".
    private List<string>? _applicableProductIds;
    private List<RenewalProductAllocation>? _productAllocations;

    [AllowNull]
    public List<string> ApplicableProductIds { get => _applicableProductIds ?? []; set => _applicableProductIds = value; }
    /// <summary>Licences per applicable product. A product with no entry has no split recorded.</summary>
    [AllowNull]
    public List<RenewalProductAllocation> ProductAllocations { get => _productAllocations ?? []; set => _productAllocations = value; }

    /// <summary>Fills what an edit didn't send from the saved renewal.</summary>
    public void KeepOmittedProducts(AccountRenewal saved)
    {
        ServiceId ??= saved.ServiceId;
        ToldOn ??= saved.ToldOn;
        Answer ??= saved.Answer;
        _applicableProductIds ??= saved.ApplicableProductIds;
        _productAllocations ??= saved.ProductAllocations.Where(a => ApplicableProductIds.Contains(a.ProductId)).ToList();
    }
}

public sealed class RenewalProductAllocation
{
    public string ProductId { get; set; } = string.Empty;
    public int LicenseCount { get; set; }
}

public sealed class ConsultancyProject
{
    public string Id { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    /// <summary>The consultant's name. Read-only: set ConsultantUserId (issue #486).</summary>
    public string Consultant { get; set; } = string.Empty;
    public string ConsultantUserId { get; set; } = string.Empty;
    /// <summary>The name of the CJT who manages it. Read-only: set CjtUserId.</summary>
    public string Cjt { get; set; } = string.Empty;
    public string CjtUserId { get; set; } = string.Empty;
    public string Status { get; set; } = "New";
    public string WorkType { get; set; } = "Healthcheck";
    public decimal EstimatedHours { get; set; }
    public bool Chargeable { get; set; }
    public bool Invoiced { get; set; }
    public decimal Revenue { get; set; }
    public decimal GrossProfit { get; set; }
    public string OrderReference { get; set; } = string.Empty;
    public string PurchaseOrderReference { get; set; } = string.Empty;
    public string StatementOfWorkName { get; set; } = string.Empty;
    public string BookedDate { get; set; } = string.Empty;
    /// <summary>The day it should finish, yyyy-MM-dd. Empty when nobody has said.</summary>
    public string DueDate { get; set; } = string.Empty;
    /// <summary>What it's stuck on, in the consultant's words. Empty when nothing is. Customer Journey reads it in ORBIT.</summary>
    public string WaitingOn { get; set; } = string.Empty;
    /// <summary>When it was completed, as a UTC time, or empty when not completed or completed before this was recorded. Read-only.</summary>
    public string CompletedAt { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>The statement of work drives its tasks (SowRules). Read-only.</summary>
    public bool SowRequired { get; set; }
    /// <summary>"None", "Created" or "Signed". Read-only.</summary>
    public string SowState { get; set; } = "None";
    /// <summary>The admin template picked when it was created; it can't be changed after.</summary>
    public string TaskTemplateId { get; set; } = string.Empty;
    // Read-only, worked out on read (ProjectTime)
    public ProjectTimeSummary? Time { get; set; }
    public bool ConsultantNeedsReplacing { get; set; }
    public bool CjtNeedsReplacing { get; set; }
    /// <summary>"", "Left" or "Moved team".</summary>
    public string ConsultantReplaceReason { get; set; } = string.Empty;
    public string CjtReplaceReason { get; set; } = string.Empty;
}

public sealed class ConsultancyTask
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string TaskName { get; set; } = string.Empty;
    public string Status { get; set; } = "New";
    public decimal EstimatedHours { get; set; }
    /// <summary>Hours it took, or null when nothing is entered. Hours worked only, never waiting for the customer.</summary>
    public decimal? ActualHours { get; set; }
    public string BookedDate { get; set; } = string.Empty;
    /// <summary>EstimatedHours can't be changed: work has started on the SOW. Read-only.</summary>
    public bool PlanFixed { get; set; }
    // Read-only, set by the SOW
    public int SortOrder { get; set; }
    public string SowKey { get; set; } = string.Empty;
    public int? SowVersion { get; set; }
    public bool OutOfDate { get; set; }
    /// <summary>Why it can't be booked or completed now, or null.</summary>
    public string? BlockedReason { get; set; }
    /// <summary>The assignee's name. Read-only: set AssignedUserId (issue #486).</summary>
    public string AssignedTo { get; set; } = string.Empty;
    public string AssignedUserId { get; set; } = string.Empty;
}

public sealed class DocumentSections
{
    private bool? _includeSignOff;
    private bool? _includePlatformOverview;
    private bool? _includeCustomerOverview;
    private bool? _includeServerSpecs;
    private bool? _includeSnowServers;
    private bool? _includeAgents;
    private bool? _includeSnowAgents;
    private bool? _includeConnectors;
    private bool? _includeSimConnectors;
    private bool? _includeAdDiscovery;
    private bool? _includeQuarantine;
    private bool? _includeCompliance;
    private bool? _includePlatformUtilisation;
    private bool? _includeCustomFields;
    private bool? _includeCloudMetering;
    private bool? _includeRecommendations;
    private bool? _includeHealthcheckAdvice;
    private bool? _includeOracleSettings;
    private bool? _includeAdditionalModules;
    private bool? _includeSmaccSettings;
    private bool? _includeAtlasPlatformSettings;
    private bool? _includeCurrencyManagement;
    private bool? _includeUsers;
    private bool? _includeCoverLogo;

    // Defaults to true so documents saved before the option keep their logo.
    public bool IncludeCoverLogo
    {
        get => _includeCoverLogo ?? true;
        set => _includeCoverLogo = value;
    }

    public bool IncludeSignOff
    {
        get => _includeSignOff ?? false;
        set => _includeSignOff = value;
    }

    public bool IncludePlatformOverview
    {
        get => _includePlatformOverview ?? _includeCustomerOverview ?? false;
        set => _includePlatformOverview = value;
    }

    public bool IncludeCustomerOverview
    {
        get => _includeCustomerOverview ?? _includePlatformOverview ?? false;
        set => _includeCustomerOverview = value;
    }

    public bool IncludeServerSpecs
    {
        get => _includeServerSpecs ?? _includeSnowServers ?? false;
        set => _includeServerSpecs = value;
    }

    public bool IncludeSnowServers
    {
        get => _includeSnowServers ?? _includeServerSpecs ?? false;
        set => _includeSnowServers = value;
    }

    public bool IncludeAgents
    {
        get => _includeAgents ?? _includeSnowAgents ?? false;
        set => _includeAgents = value;
    }

    public bool IncludeSnowAgents
    {
        get => _includeSnowAgents ?? _includeAgents ?? false;
        set => _includeSnowAgents = value;
    }

    public bool IncludeConnectors
    {
        get => _includeConnectors ?? _includeSimConnectors ?? false;
        set => _includeConnectors = value;
    }

    public bool IncludeSimConnectors
    {
        get => _includeSimConnectors ?? _includeConnectors ?? false;
        set => _includeSimConnectors = value;
    }

    public bool IncludeAdDiscovery
    {
        get => _includeAdDiscovery ?? _includeSmaccSettings ?? false;
        set => _includeAdDiscovery = value;
    }

    public bool IncludeQuarantine
    {
        get => _includeQuarantine ?? _includeSmaccSettings ?? false;
        set => _includeQuarantine = value;
    }

    public bool IncludeCompliance
    {
        get => _includeCompliance ?? _includePlatformUtilisation ?? false;
        set => _includeCompliance = value;
    }

    public bool IncludePlatformUtilisation
    {
        get => _includePlatformUtilisation ?? _includeCompliance ?? false;
        set => _includePlatformUtilisation = value;
    }

    public bool IncludeCustomFields
    {
        get => _includeCustomFields ?? false;
        set => _includeCustomFields = value;
    }

    public bool IncludeCloudMetering
    {
        get => _includeCloudMetering ?? _includeSmaccSettings ?? false;
        set => _includeCloudMetering = value;
    }

    public bool IncludeRecommendations
    {
        get => _includeRecommendations ?? _includeHealthcheckAdvice ?? false;
        set => _includeRecommendations = value;
    }

    public bool IncludeHealthcheckAdvice
    {
        get => _includeHealthcheckAdvice ?? _includeRecommendations ?? false;
        set => _includeHealthcheckAdvice = value;
    }

    public bool IncludeOracleSettings
    {
        get => _includeOracleSettings ?? _includeAdditionalModules ?? false;
        set => _includeOracleSettings = value;
    }

    public bool IncludeAdditionalModules
    {
        get => _includeAdditionalModules ?? _includeOracleSettings ?? false;
        set => _includeAdditionalModules = value;
    }

    public bool IncludeSmaccSettings
    {
        get => _includeSmaccSettings ?? (_includeAdDiscovery == true || _includeQuarantine == true || _includeCloudMetering == true);
        set => _includeSmaccSettings = value;
    }

    public bool IncludeAtlasPlatformSettings
    {
        get => _includeAtlasPlatformSettings ?? false;
        set => _includeAtlasPlatformSettings = value;
    }

    public bool IncludeCurrencyManagement
    {
        get => _includeCurrencyManagement ?? false;
        set => _includeCurrencyManagement = value;
    }

    public bool IncludeUsers
    {
        get => _includeUsers ?? false;
        set => _includeUsers = value;
    }
}

/// <summary>Issue #137: a document's review state and sign-off.</summary>
public sealed class DocumentReview
{
    /// <summary>In review, Changes requested or Approved.</summary>
    public string Status { get; set; } = string.Empty;
    public string? SubmittedBy { get; set; }
    public Guid? SubmittedByUserId { get; set; }
    public string? SubmittedAt { get; set; }
    public string? ReviewedBy { get; set; }
    public string? ReviewedAt { get; set; }
    public string? Note { get; set; }
    /// <summary>The generated version that was submitted; when approved, the frozen version signed off.</summary>
    public Guid? SnapshotId { get; set; }
}

public sealed class SamDocument
{
    public string Id { get; set; } = string.Empty;
    /// <summary>Issue #137: the review state and sign-off, changed only through /api/documents/{id}/review. Read-only here.</summary>
    public DocumentReview? Review { get; set; }
    public string DocumentName { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string? ProjectId { get; set; }
    public string ProjectName { get; set; } = string.Empty;
    /// <summary>The consultant's name. Read-only: set ConsultantUserId (issue #486).</summary>
    public string Consultant { get; set; } = string.Empty;
    public string ConsultantUserId { get; set; } = string.Empty;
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
    public Guid? TemplateId { get; set; }
    public string CustomFieldsJson { get; set; } = "{}";
    public Guid? FrozenSnapshotId { get; set; }
    public DocumentSections Sections { get; set; } = new();

    /// <summary>
    /// Content from the document tabs (sign-off, customer overview, healthcheck advice,
    /// currencies, SMACC/Atlas settings, contact imports, agents). The frontend sends these
    /// as top-level fields; only the keys in <see cref="Data.DocumentContentMapper"/> are stored.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Content { get; set; }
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

public sealed class ServerFolderStatus
{
    public string Path { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public int? OldestFileAgeMinutes { get; set; }
    public bool IsErrorFolder { get; set; }
    public string Status { get; set; } = "Green";
}

public sealed class ServerDatabaseCheck
{
    public string Name { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
}

public sealed class ServerDatabaseStatus
{
    public bool Reachable { get; set; }
    public int? LatencyMs { get; set; }
    public string Status { get; set; } = "Green";
    public string? Error { get; set; }
    public List<ServerDatabaseCheck> Databases { get; set; } = [];
}

public sealed class ServerHeartbeatRequest
{
    public string? ServerId { get; set; }
    public string? AccountId { get; set; }
    public string ServerName { get; set; } = string.Empty;
    public string? Purpose { get; set; }
    public string? OperatingSystem { get; set; }
    public int CpuUsagePercent { get; set; }
    public double RamUsageGb { get; set; }
    public int? RamTotalGb { get; set; }
    public List<ServerDrive>? Drives { get; set; }
    public List<ServerService>? Services { get; set; }
    public List<ServerFolderStatus>? Folders { get; set; }
    public ServerDatabaseStatus? Database { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    // Monitor updates and pushed settings (#755). Older agents send none of these
    public string? AgentVersion { get; set; }
    public int? SettingsRevision { get; set; }
    public int? IntervalSeconds { get; set; }
    public MonitorUpdateReport? Update { get; set; }
    public string? SettingsError { get; set; }
}

public sealed class MonitorUpdateReport
{
    public string Version { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public sealed class ServerImpactedAccount
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsHotCustomer { get; set; }
}

public sealed class MasterServer
{
    public string Id { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Owner { get; set; } = "Softcat Owned";
    public string Purpose { get; set; } = "SLM";
    public string HostingType { get; set; } = "Dedicated";
    public string? SpeEnvironment { get; set; }
    /// <summary>Null on an update leaves the links as they are; an empty list clears them.</summary>
    public List<string>? LinkedAccountIds { get; set; }
    public List<ServerImpactedAccount> ImpactedAccounts { get; set; } = [];
    public List<string> ActiveIssues { get; set; } = [];
    public string ApplicationVersion { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string CpuSpec { get; set; } = string.Empty;
    public int RamGb { get; set; }
    public string DiskStorageSummary { get; set; } = string.Empty;
    public string BackupMethod { get; set; } = "Druva";
    public string BackupFrequency { get; set; } = string.Empty;
    public string BackupRetentionPeriod { get; set; } = string.Empty;
    public string HardwareSpecStatus { get; set; } = "Green";
    public string HardwareSpecComment { get; set; } = string.Empty;
    public string ApplicationVersionStatus { get; set; } = "Green";
    public string ApplicationVersionComment { get; set; } = string.Empty;
    public int CpuUsagePercent { get; set; }
    public double RamUsageGb { get; set; }
    public List<ServerDrive> Drives { get; set; } = [];
    public List<ServerService> Services { get; set; } = [];
    public List<ServerAutomation> Automations { get; set; } = [];
    public string? LastTelemetryAt { get; set; }
    public string? MonitorRag { get; set; }
    public List<ServerFolderStatus>? Folders { get; set; }
    public ServerDatabaseStatus? Database { get; set; }
    // Set by Sync, ignored on save
    public string? CreatedAt { get; set; }
    /// <summary>Null when the server's monitor registered it.</summary>
    public string? CreatedByName { get; set; }
    public string? LastRejectedAt { get; set; }
    public string? LastRejectedReason { get; set; }
    /// <summary>What the monitor last reported about itself (db/166). Null for monitors too old to say.</summary>
    public string? MonitorVersion { get; set; }
    public int? CheckInSeconds { get; set; }
}

/// <summary>One UTC day of a server's check-ins: the highest CPU and memory it reported.</summary>
public sealed record ServerHistoryDay(DateOnly Date, decimal CpuPeakPercent, decimal RamPeakGb);

public sealed class SyncMonitorSetupFolder
{
    public string Path { get; set; } = string.Empty;
    public bool IsErrorFolder { get; set; }
}

public sealed class SyncMonitorSetupMonitor
{
    public string SyncBaseUrl { get; set; } = string.Empty;
    public string? ServerId { get; set; }
    public string? AccountId { get; set; }
    public string ServerName { get; set; } = string.Empty;
    public string Purpose { get; set; } = "SLM";
    public string HostingType { get; set; } = "Dedicated";
    public string? SpeEnvironment { get; set; }
    public int IntervalSeconds { get; set; } = 300;
    public List<string> Services { get; set; } = [];
    public List<SyncMonitorSetupFolder> Folders { get; set; } = [];
    public object? Database { get; set; }
    // Only in the monitor-setup file, never in agent-config
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ClientId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ClientSecret { get; set; }
}

/// <summary>Setup file exported from Sync for one-click import into the Service Monitor. Secret-free, except from monitor-setup.</summary>
public sealed class SyncMonitorSetupBundle
{
    public int SchemaVersion { get; set; } = 1;
    public SyncMonitorSetupMonitor Monitor { get; set; } = new();
}

public sealed class EstateSpeEnvironmentSummary
{
    public string SpeEnvironment { get; set; } = string.Empty;
    public string WorstRag { get; set; } = "Green";
    public int ServerCount { get; set; }
    public int CustomerCount { get; set; }
    public int ActiveIssueCount { get; set; }
    public List<string> Servers { get; set; } = [];
    public List<ServerImpactedAccount> ImpactedAccounts { get; set; } = [];
}

public sealed record EstateSnowAtlasExtender(
    string Name,
    string? Status,
    string? Release,
    string? LastHeartbeat,
    bool Disabled,
    string? State = null);

public sealed class EstateSnowAtlasTenant
{
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string PlatformLocation { get; set; } = string.Empty;
    public bool IsHotCustomer { get; set; }
    public string SamSupportOwner { get; set; } = string.Empty;
    public string SamSupportOwnerUserId { get; set; } = string.Empty;
    public int? OrbitScore { get; set; }
    public string? OrbitRag { get; set; }
    public string? OrbitCheckedAt { get; set; }
    public string Status { get; set; } = "unavailable";
    public string? ConnectionName { get; set; }
    public bool? ConnectionEnabled { get; set; }
    public string? LastTestStatus { get; set; }
    public string? CheckedAt { get; set; }
    public int? ActiveDevices { get; set; }
    public int? ReportingDevices { get; set; }
    public decimal? ReportingPct { get; set; }
    public int? TargetPct { get; set; }
    public int? Unseen90Days { get; set; }
    public string? NewestScan { get; set; }
    public IReadOnlyList<EstateSnowAtlasExtender> Extenders { get; set; } = [];
    public int ConnectorCount { get; set; }
    public int FailingConnectorCount { get; set; }
    public IReadOnlyList<string> ConnectorAlerts { get; set; } = [];
    public IReadOnlyList<string> ReadProblems { get; set; } = [];
    public bool NeedsAttention { get; set; }
    public IReadOnlyList<string> AttentionReasons { get; set; } = [];
}

public sealed class EstateSnowSlmTenant
{
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string PlatformLocation { get; set; } = string.Empty;
    public bool IsHotCustomer { get; set; }
    public string SamSupportOwner { get; set; } = string.Empty;
    public string SamSupportOwnerUserId { get; set; } = string.Empty;
    public int? OrbitScore { get; set; }
    public string? OrbitRag { get; set; }
    public string? OrbitCheckedAt { get; set; }
    public string Status { get; set; } = "unavailable";
    public string? ConnectionName { get; set; }
    public bool? ConnectionEnabled { get; set; }
    public string? LastTestStatus { get; set; }
    public bool? IsSpeShared { get; set; }
    public string? SpeEnvironment { get; set; }
    public string? CheckedAt { get; set; }
    public string? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public int? ActiveDevices { get; set; }
    public int? InactiveDevices { get; set; }
    public int? QuarantinedDevices { get; set; }
    public int? ReportingDevices { get; set; }
    public int? ReportingDays { get; set; }
    public decimal? ReportingPct { get; set; }
    public int? TargetPct { get; set; }
    public int? Unseen90Days { get; set; }
    public string? NewestScan { get; set; }
    public int? UsersCount { get; set; }
    public int? ApplicationsCount { get; set; }
    public int? LicencesCount { get; set; }
    public int AgentVersionsCount { get; set; }
    public int? AgentsChecked { get; set; }
    public bool AgentsSampled { get; set; }
    public IReadOnlyList<string> ReadProblems { get; set; } = [];
    public bool NeedsAttention { get; set; }
    public IReadOnlyList<string> AttentionReasons { get; set; } = [];
}

public sealed class EstateHealthResponse
{
    public string GeneratedAt { get; set; } = string.Empty;
    public IReadOnlyList<MasterServer> Servers { get; set; } = [];
    public IReadOnlyList<EstateSpeEnvironmentSummary> SpeEnvironments { get; set; } = [];
    public IReadOnlyList<EstateSnowAtlasTenant> SnowAtlasTenants { get; set; } = [];
    public IReadOnlyList<EstateSnowSlmTenant> SnowSlmTenants { get; set; } = [];
}

public sealed class SupportCase
{
    public string Id { get; set; } = string.Empty;
    public string CaseNumber { get; set; } = string.Empty;
    public string ServiceNowId { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    /// <summary>The customer's own reference, from ServiceNow (u_customer_ref). Read-only.</summary>
    public string CustomerReference { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    /// <summary>The assignee's name: the linked user's, else ServiceNow's. Read-only: set AssignedUserId (issue #486).</summary>
    public string AssignedUser { get; set; } = string.Empty;
    /// <summary>The linked Sync user's id, when the assignee is one.</summary>
    public string? AssignedUserId { get; set; }
    public bool IsActive { get; set; }
    public string Priority { get; set; } = "P3";
    public string State { get; set; } = "Open";
    public string ShortDescription { get; set; } = string.Empty;
    /// <summary>Kept for cases raised in Sync only. Null on a save means unchanged.</summary>
    public string? Description { get; set; }
    /// <summary>Issue #654: the consultancy project the case came from. Read-only: set by POST /api/consultancy/{id}/cases.</summary>
    public string? ConsultancyProjectId { get; set; }
    public string OpenedAt { get; set; } = string.Empty;
    /// <summary>A case raised with a vendor (e.g. Flexera): no ServiceNow ID, never pushed to ServiceNow.</summary>
    public bool IsVendorCase { get; set; }
    /// <summary>Where the case came from (ServiceNow, Flexera, Internal, ...). Read-only.</summary>
    public string CaseSource { get; set; } = string.Empty;
    /// <summary>Issue #439: where the case was raised (SAMSync, ORBIT, ServiceNowCustomer, ServiceNowTeam, Vendor, Unknown; CaseOrigin). Read-only.</summary>
    public string RaisedVia { get; set; } = string.Empty;
    /// <summary>When ServiceNow last updated the case (yyyy-MM-dd HH:mm, UTC), filled by the sync. Read-only.</summary>
    public string UpdatedOnSn { get; set; } = string.Empty;
    /// <summary>
    /// When the case was last actioned (ISO 8601, UTC): ServiceNow's last update for a ServiceNow case, otherwise
    /// when SAMSync last saved it. Read-only; shown as "Updated" in the case tables.
    /// </summary>
    public string LastUpdatedAt { get; set; } = string.Empty;
    /// <summary>The day a resolved or closed case was closed, else resolved (yyyy-MM-dd, UTC). Null while open. Read-only. Used by case analytics (#174) and the timeline (#178).</summary>
    public string? ClosedAt { get; set; }
    /// <summary>Issue #141: support category and subcategory, from GET /api/cases/categories. Null on a save means unchanged.</summary>
    public string? Category { get; set; }
    public string? Subcategory { get; set; }
    /// <summary>AI or User: who set the category. Read-only.</summary>
    public string? CategorySetBy { get; set; }
    /// <summary>Issue #141: the case's latest AI summary, if any. Read-only.</summary>
    public CaseAiSummary? AiSummary { get; set; }
    /// <summary>
    /// Issue #484: the cases linked to this one by hand: a vendor case's customer cases, or a customer case's vendor cases.
    /// Links from the Vendor Reference are worked out by the page. Read-only: changed through /api/cases/{id}/links.
    /// </summary>
    public List<string> LinkedCaseIds { get; set; } = [];
    /// <summary>Issue #703: on a save only, what the page held before the edit, to tell a stale value from a change.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LoadedCaseFields? Loaded { get; set; }
}

public sealed record LoadedCaseFields(string? State, bool IsActive, string? AssignedUserId);

/// <summary>Issue #21: what would go to ServiceNow. It is stored, not sent. Missing: fields SAMSync had no value for. GroupNote: where a defaulted assignment_group came from, or that none is configured.</summary>
public sealed record ServiceNowPreview(string Status, string Operation, IReadOnlyDictionary<string, string> Payload, IReadOnlyList<string> Missing, IReadOnlyList<string> Unmapped, string? GroupNote = null);

public sealed record ServiceNowPreviewResult(int StatusCode, string? Error = null, ServiceNowPreview? Preview = null);

/// <summary>Issue #434: a ServiceNow case asked for from one health check advice item. Priority is one of CaseRaising.Priorities.</summary>
public sealed record AdviceCaseRequest(string? ShortDescription, string? Details, string? Priority, string? Category, string? Subcategory);

/// <summary>Issue #434: the case request for one advice item. Status is the outbound queue's, so "NotSent" until sending is allowed.</summary>
public sealed record AdviceCaseStatus(string RecommendationId, string Status, string RaisedBy, string RaisedAt);

/// <summary>Issue #434: a health check's customer, its ServiceNow account, and the advice items that have a case request.</summary>
public sealed record AdviceCases(string Customer, string ServiceNowAccount, IReadOnlyList<AdviceCaseStatus> Items);

public sealed record AdviceCaseResult(int StatusCode, string? Error = null, AdviceCaseStatus? Item = null);

/// <summary>Issue #141: an AI summary of a ServiceNow case. Advisory only.</summary>
public sealed class CaseAiSummary
{
    /// <summary>Pending, Ready or Failed. A Failed summary still carries the previous Summary, if there was one.</summary>
    public string Status { get; set; } = "Pending";
    /// <summary>When the summary was last confirmed current (ISO 8601, UTC).</summary>
    public string? GeneratedAt { get; set; }
    /// <summary>ServiceNow updated the case after the summary was made.</summary>
    public bool Stale { get; set; }
    /// <summary>Someone asked for a new summary and it hasn't run yet.</summary>
    public bool Queued { get; set; }
    public string? Error { get; set; }
    /// <summary>what_has_been_done, next_actions, waiting_on, risk, key_facts.</summary>
    public System.Text.Json.JsonElement? Summary { get; set; }
}

/// <summary>The outcome of asking for a case to be summarised.</summary>
public sealed record SummaryRequestResult(int StatusCode, string? Error = null);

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
    /// <summary>Request only: create a new SAMSync customer from this ServiceNow account and map it.</summary>
    public bool CreateAccount { get; set; }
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
    /// <summary>Issue #486: whether work can be given to them. Pickers offer active users who can.</summary>
    public bool CanBeAssigned { get; set; } = true;
    /// <summary>The kinds of work their team does: each picker offers only people with its kind.</summary>
    public IReadOnlyList<string> WorkKinds => SamSyncOrbit.SharedData.TeamWork.KindsFor(TeamName);
}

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
    public string? LayoutJson { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class CustomPage
{
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string HtmlContent { get; set; } = string.Empty;
    public string? LayoutJson { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class CustomReportDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Visibility { get; set; } = "Shared";
    public string PagesJson { get; set; } = "[]";
    public string? CreatedByUserId { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public string UpdatedByName { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
    public bool CanEdit { get; set; }
}

public sealed record SaveCustomReportRequest(
    string Name,
    string? Description,
    string? Visibility,
    string? PagesJson);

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
    /// <summary>In-memory data only, for the delete check. Never sent to or read from the browser.</summary>
    [JsonIgnore]
    public string? AuthorEmail { get; set; }
    public string Body { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public List<NoteAttachment> Attachments { get; set; } = [];
}

/// <summary>Issue #173: one interaction with a customer.</summary>
public sealed class AccountActivity
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string Type { get; set; } = "Call";
    /// <summary>The day it happened, yyyy-MM-dd.</summary>
    public string Date { get; set; } = string.Empty;
    public string Attendees { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string? FollowUpDate { get; set; }
    /// <summary>The follow-up owner's name. Read-only: set FollowUpOwnerUserId (issue #486); a name from before that matched nobody stays.</summary>
    public string? FollowUpOwner { get; set; }
    public string? FollowUpOwnerUserId { get; set; }
    public bool FollowUpDone { get; set; }
    /// <summary>The account's contacts it was with (issue #180). Others are dropped when it's saved.</summary>
    public List<string> ContactIds { get; set; } = [];
    /// <summary>Issue #663: the case or project it was logged from, of the same account. Set when logged, then kept.</summary>
    public string? CaseId { get; set; }
    public string? ConsultancyProjectId { get; set; }
    /// <summary>Read-only: who logged it.</summary>
    public string AuthorName { get; set; } = string.Empty;
    /// <summary>Read-only: whether the caller may edit or delete it.</summary>
    public bool CanEdit { get; set; }
    /// <summary>Read-only: "samsync", or "orbit" for a summary ORBIT wrote when it made a document (issue #533).</summary>
    public string SourceApp { get; set; } = "samsync";
    [System.Text.Json.Serialization.JsonIgnore]
    public string AuthorEmail { get; set; } = string.Empty;
}

public sealed record PageStudioStateDto(
    Dictionary<string, PageOverride> Overrides,
    List<CustomPage> CustomPages);

/// <summary>One spell a customer was HOT, for the HOT Customers page's history. Read-only.</summary>
public sealed class HotCustomerPeriod
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    /// <summary>ISO 8601; null when the start was never recorded.</summary>
    public string? StartedAt { get; set; }
    /// <summary>ISO 8601; null while the customer is still HOT.</summary>
    public string? EndedAt { get; set; }
    public string? LevelAtStart { get; set; }
    public string? Reason { get; set; }
    public string? Resolution { get; set; }
    public string StartedBy { get; set; } = string.Empty;
    public string EndedBy { get; set; } = string.Empty;
    /// <summary>Whole days HOT, to now while ongoing; null when the start is unknown.</summary>
    public int? DurationDays { get; set; }
}
