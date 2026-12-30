namespace SamSyncOrbit.SharedData.Entities;

// =============================================================================
// shared.* entities
// =============================================================================

public sealed class SharedUser
{
    public Guid Id { get; set; }
    public Guid? EntraOid { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string AppRole { get; set; } = "ReadOnly";
    public string? TeamName { get; set; }
    public string? SubRole { get; set; }
    public string? Specialties { get; set; }
    public string? ServicenowUserId { get; set; }
    public string? SignatureBlobUri { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Issue #486: the admin console's "Can be assigned to". Sync only offers active users who have it (db/098).</summary>
    public bool CanBeAssigned { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
    /// <summary>Carried in the session cookie. Add one to sign the person out everywhere (db/040).</summary>
    public int SessionVersion { get; set; }
    /// <summary>Issue #580: personal details removed; the row stays as "Former staff member" (db/140).</summary>
    public DateTimeOffset? AnonymisedAt { get; set; }
}

public sealed class SharedLocalCredential
{
    public Guid UserId { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public bool MustChangePassword { get; set; } = true;
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset PasswordUpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedAccessRequest
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? TeamName { get; set; }
    public string RequestedRole { get; set; } = "ReadOnly";
    public string? Justification { get; set; }
    public string Status { get; set; } = "Pending";
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedUserPreference
{
    public Guid UserId { get; set; }
    public bool IsMorningSummaryEnabled { get; set; } = true;
    public DateTimeOffset? LastSummarySentAt { get; set; }
    public string? LastSeenWhatsNewVersion { get; set; }
    public string ChannelsJson { get; set; } = "{\"inApp\": true, \"email\": true, \"teams\": false}";
    public string DashboardPrefsJson { get; set; } = "{}";
    /// <summary>Issue #660 (db/151): a JSON list of event types this person has switched off.</summary>
    public string MutedNotificationTypes { get; set; } = "[]";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedAccount
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? SoftcatAcctCode { get; set; }
    public string? ServicenowAccountId { get; set; }
    public string? PrimarySnowId { get; set; }
    public string? AccountManager { get; set; }
    /// <summary>Set when someone edits the account manager in SAMSync or ORBIT. The ServiceNow sync then leaves it alone (db/056).</summary>
    public DateTimeOffset? AccountManagerSetLocallyAt { get; set; }
    public string? BillingSchedule { get; set; }
    public bool IsLapsed { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    /// <summary>Set when the customer left the service. The account and its data stay for reporting (db/019).</summary>
    public DateTimeOffset? RetiredAt { get; set; }
    public Guid? RetiredByUserId { get; set; }
    public string? RetiredReason { get; set; }
    /// <summary>Issue #556: the parent account, for a group of related customers (db/136). Set by hand in Sync only.</summary>
    public Guid? ParentAccountId { get; set; }
    /// <summary>Issue #580: while on, retention and the anonymise actions leave this account's data alone (db/140).</summary>
    public bool LegalHold { get; set; }
}

public sealed class SharedAccountIdentifier
{
    public Guid Id { get; set; }
    public Guid? AccountId { get; set; }
    public string IdentifierType { get; set; } = string.Empty;
    public string IdentifierValue { get; set; } = string.Empty;
    public string? ExternalName { get; set; }
    public string? SiteScope { get; set; }
    public bool IsPrimary { get; set; }
    public string MappingStatus { get; set; } = "Pending";
    public DateTimeOffset FirstSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SharedContact
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? JobRole { get; set; }
    public string? AccountPermission { get; set; }
    public string? SnowPortalUsername { get; set; }
    public DateTimeOffset? ApplicationInvitedAt { get; set; }
    public DateTimeOffset? ApplicationLastActiveAt { get; set; }
    public bool IsLeadContact { get; set; }
    public bool IsImportedUser { get; set; }
    public string? ServicenowContactId { get; set; }
    public Guid? LastDocumentId { get; set; }
    public string? StakeholderRole { get; set; }
    public string? Influence { get; set; }
    /// <summary>Issue #556: who the contact reports to, on the same account (db/136).</summary>
    public Guid? ReportsToContactId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    /// <summary>Issue #580: personal details removed (db/140). The connector never writes them back.</summary>
    public DateTimeOffset? AnonymisedAt { get; set; }
}

public sealed class SharedPlatformConnection
{
    public Guid Id { get; set; }
    public Guid? AccountId { get; set; }
    public string PlatformType { get; set; } = string.Empty;
    public string ConnectionName { get; set; } = string.Empty;
    public string? BaseUrl { get; set; }
    public string? TenantOrSiteKey { get; set; }
    public string AuthMode { get; set; } = string.Empty;
    public string? KeyVaultSecretRef { get; set; }
    public bool IsSpeShared { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset? LastTestedAt { get; set; }
    public string? LastTestStatus { get; set; }
    public int RateLimitRpm { get; set; } = 60;
    public int ConsecutiveFailures { get; set; }
    public string CircuitState { get; set; } = "Closed";
    public DateTimeOffset? CircuitOpenedAt { get; set; }
    public string? LastError { get; set; }
    public bool HasCredentials { get; set; }
    public string? ClientIdDisplay { get; set; }
    public string? SecretHint { get; set; }
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SharedConnectionDataset
{
    public Guid Id { get; set; }
    public Guid ConnectionId { get; set; }
    public string DatasetKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Direction { get; set; } = "Inbound";
    public string TargetSchema { get; set; } = string.Empty;
    public string TargetTable { get; set; } = string.Empty;
    public int PollingIntervalMinutes { get; set; } = 60;
    public bool IsEnabled { get; set; } = true;
    public string SelectedFieldsJson { get; set; } = "[]";
    public string FilterConfigJson { get; set; } = "{}";
    public string? LastWatermark { get; set; }
    public DateTimeOffset? LastPolledAt { get; set; }
    public string? LastPollStatus { get; set; }
    public int LastRecordCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedConnectorRecord
{
    public Guid Id { get; set; }
    public Guid ConnectionId { get; set; }
    public Guid? DatasetId { get; set; }
    public Guid? AccountId { get; set; }
    public string PlatformType { get; set; } = string.Empty;
    public string DatasetKey { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
    public string PayloadSha256 { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string? CanonicalEntityTable { get; set; }
    public Guid? CanonicalEntityId { get; set; }
    public DateTimeOffset? SourceUpdatedAt { get; set; }
    public DateTimeOffset SyncedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>One vendor release notes page (today Flexera's docs.flexera.com), kept by the FlexeraDocs connector.</summary>
public sealed class SharedVendorReleaseNote
{
    public Guid Id { get; set; }
    public Guid? ConnectionId { get; set; }
    public string Vendor { get; set; } = "Flexera";
    public string Url { get; set; } = string.Empty;
    public string ProductSlug { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string PageSlug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ContentText { get; set; } = string.Empty;
    public string ContentHtml { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public DateTimeOffset FirstSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastCheckedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastChangedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedProduct
{
    public Guid Id { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSet { get; set; } = string.Empty;
    public string ProductVendor { get; set; } = string.Empty;
    public bool IsConnector { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SharedAccountProduct
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid ProductId { get; set; }
    public string? OrderRef { get; set; }
    public string? Schedule { get; set; }
    public bool PassedAggregationTest { get; set; }
    public bool PassedPortalTest { get; set; }
    public string? TestingNote { get; set; }
    /// <summary>Where the product came from: 'SnowAtlas' for a Snow Atlas licence, null when added by hand (db/073).</summary>
    public string? Source { get; set; }
    /// <summary>The licence reference in <see cref="Source"/>, so a second read updates this row instead of adding one.</summary>
    public string? SourceRef { get; set; }
    /// <summary>When the licence stopped appearing in Snow Atlas. The product is kept.</summary>
    public DateTimeOffset? EndedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SharedAccountRenewal
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string? BillingSchedule { get; set; }
    public string? DealLength { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int LicenseCount { get; set; }
    public bool IsExpired { get; set; }
    public bool IsNoticeServed { get; set; }
    /// <summary>Set by a db/111 trigger, never by the apps.</summary>
    public DateTimeOffset? NoticeServedAt { get; set; }
    public string? Note { get; set; }
    public string RenewalKeysJson { get; set; } = "[]";
    /// <summary>Issue #136 (db/035): who is accountable, the next follow-up, and the outcome.</summary>
    public Guid? OwnerUserId { get; set; }
    public string? NextAction { get; set; }
    public DateOnly? NextActionDue { get; set; }
    public string Outcome { get; set; } = "Open";
    public DateTimeOffset? OutcomeAt { get; set; }
    /// <summary>db/118: what they bought, when they were told it's ending, and their answer: Staying, Leaving or Not sure. Recorded in ORBIT or here.</summary>
    public Guid? ServiceId { get; set; }
    public DateOnly? ToldOn { get; set; }
    public Guid? ToldByUserId { get; set; }
    public string? Answer { get; set; }
    public DateOnly? AnsweredOn { get; set; }
    /// <summary>db/130 (issue #549): what the renewal is worth in pounds, or null when nobody has said.</summary>
    public decimal? RenewalValue { get; set; }
    /// <summary>db/130: the decide-by day the "Renewal Decision Due" rule last reminded about. Set by the engine only.</summary>
    public DateOnly? DecisionRemindedFor { get; set; }
    /// <summary>db/163: "connector" for a connector's per-licence renewal, which never takes on SAM Intelligence; null when a person made it.</summary>
    public string? Source { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SharedRenewalProduct
{
    public Guid RenewalId { get; set; }
    public Guid AccountProductId { get; set; }
    public int? LicenseCount { get; set; }
}

/// <summary>
/// Issue #548 (db/128): one day's licence position for a customer and publisher, from a connector reading.
/// Owned: the licences' quantities. Required and Shortfall: from the compliance summary, null when the reading had none.
/// Shortfall adds up each application's own gap, so a surplus on one product never hides a gap on another.
/// </summary>
public sealed class SharedLicencePosition
{
    public Guid AccountId { get; set; }
    public string Source { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public DateOnly SnapshotDate { get; set; }
    public int LicencesOwned { get; set; }
    public int? LicencesRequired { get; set; }
    public int? Shortfall { get; set; }
    public Guid? ConnectionId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Issue #682: an unusual change in a customer's device or licence shortfall count (db/156).</summary>
public sealed class SharedUsageAnomaly
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Source { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public int Value { get; set; }
    public int Usual { get; set; }
    public int Low { get; set; }
    public int High { get; set; }
    public DateOnly ReadingDate { get; set; }
    public DateOnly DetectedOn { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public Guid? AcknowledgedBy { get; set; }
    public DateOnly? SnoozedUntil { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SharedCase
{
    /// <summary>A Resolved or Closed case is inactive whatever its source says; otherwise the source's flag stands. See db/044.</summary>
    public static bool ActiveFor(string? state, bool sourceActive) =>
        sourceActive
        && !string.Equals(state?.Trim(), "Resolved", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(state?.Trim(), "Closed", StringComparison.OrdinalIgnoreCase);

    public Guid Id { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? ContactId { get; set; }
    public Guid? AssignedUserId { get; set; }
    /// <summary>ServiceNow's assigned_to (sys_user sys_id), kept even when no SAMSync user has it yet (db/027).</summary>
    public string? ServicenowAssignedToId { get; set; }
    /// <summary>The assignee's name in ServiceNow.</summary>
    public string? ServicenowAssignedToName { get; set; }
    public Guid? ParentCaseId { get; set; }
    /// <summary>Issue #654: the consultancy project the case came from (db/150).</summary>
    public Guid? ConsultancyProjectId { get; set; }
    public string CaseSource { get; set; } = "ServiceNow";
    public bool IsHotCase { get; set; }
    public string? CaseNumber { get; set; }
    public string? ServicenowCaseId { get; set; }
    public string? ServicenowOpenedById { get; set; }
    public string? VendorName { get; set; }
    public string? VendorCaseRef { get; set; }
    /// <summary>The customer's own reference: ServiceNow's u_customer_ref (db/026).</summary>
    public string? CustomerReference { get; set; }
    public string? EmailMessageId { get; set; }
    /// <summary>A case raised with a vendor (e.g. Flexera). It has no ServiceNow ID and is never pushed to ServiceNow.</summary>
    public bool IsVendorCase { get; set; }
    /// <summary>Issue #439: where the case was raised, one of <see cref="CaseOrigin"/> (db/074).</summary>
    public string RaisedVia { get; set; } = CaseOrigin.Unknown;
    /// <summary>ServiceNow's sys_updated_on for the case, set by the ServiceNow sync ("Updated On SN").</summary>
    public DateTimeOffset? ServicenowUpdatedAt { get; set; }
    /// <summary>Issue #150: the newest comment or work note in ServiceNow written by a person, not an integration or system user (db/085). Read only.</summary>
    public DateTimeOffset? LastHumanResponseAt { get; set; }
    /// <summary>When the case's ServiceNow journal was last read for <see cref="LastHumanResponseAt"/>; null if never.</summary>
    public DateTimeOffset? HumanResponseCheckedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Priority { get; set; }
    public string State { get; set; } = "Open";
    public string? AssignmentGroup { get; set; }
    public string? ShortDescription { get; set; }
    public string? Description { get; set; }
    public string? CloseNotes { get; set; }
    /// <summary>Issue #141: support category from <see cref="CaseCategories"/> (db/034).</summary>
    public string? Category { get; set; }
    public string? Subcategory { get; set; }
    /// <summary>AI or User. The AI never overwrites a user's choice.</summary>
    public string? CategorySetBy { get; set; }
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    /// <summary>Issue #580: free text removed under retention (db/140). The connector never writes it back.</summary>
    public DateTimeOffset? AnonymisedAt { get; set; }
}

/// <summary>Issue #439: where a case was raised ("Raised via"). Never a guess: Unknown when the data can't tell. db/074 backfills with the same rule.</summary>
public static class CaseOrigin
{
    public const string SamSync = "SAMSync";
    public const string Orbit = "ORBIT";
    public const string ServiceNowCustomer = "ServiceNowCustomer";
    public const string ServiceNowTeam = "ServiceNowTeam";
    public const string Vendor = "Vendor";
    public const string Unknown = "Unknown";

    /// <summary>ServiceNow channels (contact_type) only a customer starts: the portal and email-to-case. Phone, chat and walk-in are typed in by our people, so they tell nothing.</summary>
    public static readonly IReadOnlySet<string> CustomerChannels = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "web", "email", "self-service" };

    /// <summary>
    /// A ServiceNow case's origin, first match wins:
    /// 1. SAMSync or ORBIT already set it (SAMSync made the case; the sync later finds it by number) -> kept.
    /// 2. ORBIT asked for it (its request, or correlation_id ORBIT|&lt;problem&gt;) -> ORBIT.
    /// 3. opened_by is a SAMSync user's ServiceNow ID -> ServiceNow: our team.
    /// 4. opened_by is a customer contact, or the channel is in <see cref="CustomerChannels"/> -> ServiceNow: customer.
    /// 5. Otherwise Unknown.
    /// </summary>
    public static string ForServiceNow(string? current, bool askedByOrbit, bool openedByOurUser, bool openedByContact, string? channel) =>
        current is SamSync or Orbit ? current
        : askedByOrbit ? Orbit
        : openedByOurUser ? ServiceNowTeam
        : openedByContact || CustomerChannels.Contains(channel?.Trim() ?? "") ? ServiceNowCustomer
        : Unknown;

    /// <summary>What the case shows: a vendor case is Vendor whoever recorded it (the vendor tick can change in SAMSync).</summary>
    public static string Shown(SharedCase c) => c.IsVendorCase ? Vendor : c.RaisedVia;
}

public sealed class SamAccountActivity
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string ActivityType { get; set; } = "Call";
    public DateOnly ActivityDate { get; set; }
    /// <summary>Issue #663: the case or project it was logged from (db/150).</summary>
    public Guid? CaseId { get; set; }
    public Guid? ConsultancyProjectId { get; set; }
    public string Attendees { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public DateOnly? FollowUpDate { get; set; }
    /// <summary>The owner's name: kept in step with FollowUpOwnerUserId, or a name typed before db/098 that matched no user.</summary>
    public string? FollowUpOwner { get; set; }
    public Guid? FollowUpOwnerUserId { get; set; }
    public bool FollowUpDone { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    /// <summary>Issue #533 (db/117): "samsync", or "orbit" for the entry ORBIT leaves when it makes a document (one per document, by source_ref).</summary>
    public string SourceApp { get; set; } = "samsync";
}

/// <summary>Issue #180: a contact an activity was with (db/109).</summary>
public sealed class SamActivityContact
{
    public Guid ActivityId { get; set; }
    public Guid ContactId { get; set; }
}

public sealed class SharedTimelineNote
{
    public Guid Id { get; set; }
    public string EntityType { get; set; } = "Account";
    public Guid EntityId { get; set; }
    public Guid? AuthorUserId { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public string Body { get; set; } = string.Empty;
    public string AttachmentsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Issue #141: the latest AI summary of a case (db/033). The notes sent to the model are never stored.</summary>
public sealed class SharedCaseSummary
{
    public Guid CaseId { get; set; }
    public string Status { get; set; } = "Pending";
    public string? SummaryJson { get; set; }
    public string? HistoryHash { get; set; }
    public string? Model { get; set; }
    public DateTimeOffset? GeneratedAt { get; set; }
    public DateTimeOffset? AttemptedAt { get; set; }
    public DateTimeOffset? RequestedAt { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public string? Error { get; set; }
}

/// <summary>Issue #484: a vendor case linked by hand to a customer case (db/095). Links from the Vendor Reference aren't stored.</summary>
public sealed class SharedVendorCaseLink
{
    public Guid VendorCaseId { get; set; }
    public Guid CustomerCaseId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

/// <summary>Issue #140: platform-wide settings in the live database, such as the live/demo data switch.</summary>
public sealed class SharedAppSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

public sealed class SharedAuditLog
{
    public Guid Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public string Action { get; set; } = string.Empty;
    public string EntitySchema { get; set; } = string.Empty;
    public string EntityTable { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public string DiffJson { get; set; } = "{}";
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}

// =============================================================================
// samsync.* entities
// =============================================================================

public sealed class SamLookupItem
{
    public Guid Id { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One spell a customer was HOT (db/028). EndedAt is null while they still are; StartedAt is null when unknown.</summary>
public sealed class SamHotCustomerPeriod
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? LevelAtStart { get; set; }
    /// <summary>Why the customer was made HOT (db/029).</summary>
    public string? Reason { get; set; }
    /// <summary>How it was resolved, given when HOT was removed (db/029).</summary>
    public string? Resolution { get; set; }
    public Guid? StartedByUserId { get; set; }
    public Guid? EndedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One of a customer's platforms (db/161). See <see cref="AccountPlatformRows"/>.</summary>
public sealed class SamAccountPlatform
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Platform { get; set; } = string.Empty;
    public string? Location { get; set; }
    public bool IsMain { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SamAccountProfile
{
    public Guid AccountId { get; set; }
    public Guid? PlatformLookupId { get; set; }
    public Guid? PlatformLocationLookupId { get; set; }
    public string CustomerType { get; set; } = "Platform";
    public bool IsManagedService { get; set; }
    public string? ManagedServiceType { get; set; }
    /// <summary>Issue #547: the managed service's SLA policy (<see cref="SlaPolicy"/>, db/124). Null means the escalation rule's limits.</summary>
    public Guid? SlaPolicyId { get; set; }
    public bool IsHotCustomer { get; set; }
    public string? HotLevelCode { get; set; }
    public int? DeviceCount { get; set; }
    /// <summary>'SnowAtlas' when the count was filled from Snow Atlas, null when typed by hand (db/073).</summary>
    public string? DeviceCountSource { get; set; }
    /// <summary>When the count was last set, by hand or from a Snow Atlas reading. Null on counts from before db/073.</summary>
    public DateTimeOffset? DeviceCountSetAt { get; set; }
    public DateOnly? NextRenewalDate { get; set; }
    public Guid? SamSupportUserId { get; set; }
    public Guid? IntelAnalystUserId { get; set; }
    public Guid? L3EscalationUserId { get; set; }
    public Guid? ItxmSpecialistUserId { get; set; }
    // The four people fields are picked from lists in samsync.lookup_catalog (db/016). The *UserId
    // columns above are the older way and are only read when no list entry is set.
    public Guid? SamSupportLookupId { get; set; }
    public Guid? IntelAnalystLookupId { get; set; }
    public Guid? L3EscalationLookupId { get; set; }
    public Guid? ItxmSpecialistLookupId { get; set; }
    /// <summary>Issue #535: ITXM Specialist is a typed name (db/108), not a user. The two ItxmSpecialist ids above are the old way, cleared when it's set.</summary>
    public string? ItxmSpecialist { get; set; }
    /// <summary>The Customer Journey (CJT) contact, set in ORBIT (db/056).</summary>
    public Guid? CjtContactUserId { get; set; }
    public string IntelFlagsJson { get; set; } = "{}";
    public string IntelVendorsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SamConsultancyProject
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ConsultantUserId { get; set; }
    /// <summary>db/169: the Customer Journey person who manages the project.</summary>
    public Guid? CjtUserId { get; set; }
    public string ProjectName { get; set; } = string.Empty;
    public string StatusCode { get; set; } = "New";
    public string WorkTypeCode { get; set; } = "Healthcheck";
    public decimal EstimatedHours { get; set; }
    public bool IsChargeable { get; set; } = true;
    public bool IsInvoiced { get; set; }
    public decimal Revenue { get; set; }
    public decimal GrossProfit { get; set; }
    public string CurrencyCode { get; set; } = "GBP";
    public string? OrderRef { get; set; }
    public string? PoRef { get; set; }
    public string? SowName { get; set; }
    public DateTimeOffset? BookedAt { get; set; }
    public DateOnly? DueOn { get; set; }
    public string WaitingOn { get; set; } = string.Empty;
    /// <summary>Set by a db/111 trigger, never by the apps.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Description { get; set; }
    /// <summary>db/168: true for projects created in Sync since the SOW began to drive the tasks (SowRules).</summary>
    public bool SowRequired { get; set; }
    public DateTimeOffset? SowLockedAt { get; set; }
    public string SowOverrideReason { get; set; } = string.Empty;
    public Guid? SowOverrideByUserId { get; set; }
    public DateTimeOffset? SowOverrideAt { get; set; }
    public string TaskTemplateId { get; set; } = string.Empty;
    /// <summary>db/170: what the daily project alerts last told people, so they tell once. Written only by that rule.</summary>
    public string TimeAlerted { get; set; } = string.Empty;
    public Guid? ConsultantAlertedUserId { get; set; }
    public Guid? CjtAlertedUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SamConsultancyTask
{
    public Guid Id { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? DocumentId { get; set; }
    /// <summary>Issue #551 (db/131): the playbook run that made the task, if any.</summary>
    public Guid? PlaybookRunId { get; set; }
    public Guid? AssignedUserId { get; set; }
    public string TaskName { get; set; } = string.Empty;
    public string StatusCode { get; set; } = "New";
    public decimal EstimatedHours { get; set; }
    /// <summary>db/170: hours worked. Null means nothing entered.</summary>
    public decimal? ActualHours { get; set; }
    public DateTimeOffset? BookedAt { get; set; }
    public int SortOrder { get; set; }
    /// <summary>db/168: which SOW item made it. Empty for one added by hand or by a playbook.</summary>
    public string SowKey { get; set; } = string.Empty;
    public int? SowVersion { get; set; }
    /// <summary>A newer SOW version was started: somebody has to confirm it still applies.</summary>
    public bool SowOutOfDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SamDocumentEntity
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? ConsultantUserId { get; set; }
    public Guid? GeneratedFileId { get; set; }
    public string DocumentName { get; set; } = string.Empty;
    public DateOnly DocumentDate { get; set; } = LondonClock.Today();
    public string Status { get; set; } = "Draft";
    public string DocumentFormat { get; set; } = "Classic Snow Healthcheck";
    public decimal InHoursDays { get; set; }
    public decimal OutOfHoursDays { get; set; }
    public decimal TotalConsultancyDays { get; set; }
    public string? PortalUrl { get; set; }
    public string? PortalAuthMethod { get; set; } = "SSO";
    public int InventoriedDevices { get; set; }
    public int CompliantApplications { get; set; }
    public int OverlicensedApplications { get; set; }
    public int UnderlicensedApplications { get; set; }
    public int SupportCases12m { get; set; }
    public string? GeneratedPdfBlobUri { get; set; }
    public string IncludedProductIdsJson { get; set; } = "[]";
    public string SectionFlagsJson { get; set; } = "{}";
    public string SignoffJson { get; set; } = "{}";
    public string AssessmentMetricsJson { get; set; } = "{}";
    public string CurrenciesJson { get; set; } = "[]";
    public string AgentsJson { get; set; } = "{}";
    public Guid? TemplateId { get; set; }
    public string CustomFieldsJson { get; set; } = "{}";
    public Guid? FrozenSnapshotId { get; set; }
    /// <summary>Issue #137 (db/036): null when the document isn't in the review workflow.</summary>
    public string? ReviewStatus { get; set; }
    public Guid? ReviewSnapshotId { get; set; }
    public DateTimeOffset? ReviewSubmittedAt { get; set; }
    public Guid? ReviewSubmittedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public string? ReviewNote { get; set; }
    /// <summary>db/037: why a new version was started after a Final, until the next version is generated.</summary>
    public string? RevisionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SamDocumentRecommendation
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public string Severity { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SamMasterServer
{
    /// <summary>A server is late (and its monitor RAG Red) once its last heartbeat is older than this. The monitor's own interval isn't stored.</summary>
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(30);

    public Guid Id { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? ConnectionId { get; set; }
    public Guid? LatestDocumentId { get; set; }
    public string ServerName { get; set; } = string.Empty;
    public string ServerOwner { get; set; } = "Softcat Owned";
    public string ServerPurpose { get; set; } = "SLM";
    public string? AppVersion { get; set; }
    public string? OperatingSystem { get; set; }
    public string? CpuSpec { get; set; }
    public int RamGb { get; set; }
    public string? DiskStorageSummary { get; set; }
    public string? BackupMethod { get; set; } = "Druva";
    public string? BackupFrequency { get; set; }
    public string? BackupRetentionPeriod { get; set; }
    public string HwSpecRag { get; set; } = "Green";
    public string? HwSpecComment { get; set; }
    public string AppVersionRag { get; set; } = "Green";
    public string? AppVersionComment { get; set; }
    public string OverallRag { get; set; } = "Green";
    public decimal? LatestCpuUsagePct { get; set; }
    public decimal? LatestRamUsageGb { get; set; }
    public string DrivesJson { get; set; } = "[]";
    public string ServicesJson { get; set; } = "[]";
    public string AutomationsJson { get; set; } = "[]";
    public string FoldersJson { get; set; } = "[]";
    public string? DatabaseJson { get; set; }
    public string MonitorRag { get; set; } = "Green";
    public string HostingType { get; set; } = "Dedicated";
    public string? SpeEnvironment { get; set; }
    public string? LastAlertedRag { get; set; }
    public DateTimeOffset? LastTelemetryAt { get; set; }
    /// <summary>The last heartbeat Sync refused from this server's monitor (db/157).</summary>
    public DateTimeOffset? LastRejectedAt { get; set; }
    public string? LastRejectedReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Many-to-many link between hosted servers and customer accounts (db/144).</summary>
public sealed class SamServerAccount
{
    public Guid ServerId { get; set; }
    public Guid AccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SamServerPerformanceLog
{
    public Guid Id { get; set; }
    public Guid ServerId { get; set; }
    public DateTimeOffset CheckedInAt { get; set; } = DateTimeOffset.UtcNow;
    public decimal CpuUsagePct { get; set; }
    public decimal RamUsageGb { get; set; }
}

/// <summary>Issue #595 (db/143): shared draft email templates managed by Admins and copied locally in Sync.</summary>
public sealed class SamEmailTemplate
{
    public const int MaxNameLength = 200;
    public const int MaxSubjectLength = 300;
    public const int MaxBodyLength = 10000;

    // KEEP IN STEP with db/143_email_templates.sql
    public static readonly string[] ValidCategories = ["Vulnerability", "Maintenance", "ServiceUpdate", "Incident"];

    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "ServiceUpdate";
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public static IReadOnlyList<SamEmailTemplate> SeedDefaults()
    {
        var seededAt = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
        return
        [
            new()
            {
                Id = Guid.Parse("a1000000-0000-4000-8000-000000000001"),
                Name = "Vulnerability notification",
                Category = "Vulnerability",
                Subject = "[Action Required] {{platform}} security update for {{customerName}} ({{date}})",
                Body = "Hi {{contactName}},\n\nWe have identified a vulnerability affecting {{platform}} for {{customerName}} as of {{date}}.\n\nPlease review the recommended remediation steps below and let our Sync support team know if you need any assistance scheduling the update.\n\nKind regards,\nSAM Operations Team",
                IsActive = true,
                CreatedAt = seededAt,
                UpdatedAt = seededAt,
            },
            new()
            {
                Id = Guid.Parse("a1000000-0000-4000-8000-000000000002"),
                Name = "Maintenance notice",
                Category = "Maintenance",
                Subject = "Planned {{platform}} maintenance notice — {{customerName}} ({{date}})",
                Body = "Hi {{contactName}},\n\nThis is a notice of planned maintenance for {{customerName}}'s {{platform}} environment scheduled for {{date}}.\n\nDuring the maintenance window, brief service interruptions may occur. We will confirm via Sync once work is complete.\n\nKind regards,\nSAM Operations Team",
                IsActive = true,
                CreatedAt = seededAt,
                UpdatedAt = seededAt,
            },
            new()
            {
                Id = Guid.Parse("a1000000-0000-4000-8000-000000000003"),
                Name = "Service or customer update",
                Category = "ServiceUpdate",
                Subject = "{{platform}} service update for {{customerName}} — {{date}}",
                Body = "Hi {{contactName}},\n\nHere is your latest {{platform}} service update for {{customerName}} ({{date}}).\n\nKey highlights and upcoming actions are noted below. Please reply if you would like to walk through anything with your Sync team.\n\nKind regards,\nSAM Operations Team",
                IsActive = true,
                CreatedAt = seededAt,
                UpdatedAt = seededAt,
            },
            new()
            {
                Id = Guid.Parse("a1000000-0000-4000-8000-000000000004"),
                Name = "Incident or outage communication",
                Category = "Incident",
                Subject = "[Incident Update] {{platform}} service disruption — {{customerName}} ({{date}})",
                Body = "Hi {{contactName}},\n\nWe are investigating an active incident affecting {{platform}} for {{customerName}} (reported {{date}}).\n\nCurrent impact and next update time are summarised below. Our team is monitoring closely and will share further updates as they are confirmed in Sync.\n\nKind regards,\nSAM Operations Team",
                IsActive = true,
                CreatedAt = seededAt,
                UpdatedAt = seededAt,
            },
        ];
    }
}

// =============================================================================
// orbit.* entities
// =============================================================================

public sealed class OrbitAccountSetting
{
    public Guid AccountId { get; set; }
    public DateTimeOffset? MutedUntil { get; set; }
    public string? MuteReason { get; set; }
    public bool IsLapsedArchived { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class OrbitPlatformCheck
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ConnectionId { get; set; }
    public string SourcePlatform { get; set; } = "SnowAtlas";
    public string Status { get; set; } = "Healthy";
    public DateTimeOffset CheckedAt { get; set; } = DateTimeOffset.UtcNow;
    public int StaleDeviceCount { get; set; }
    public int QuarantineCount { get; set; }
    public string SummaryJson { get; set; } = "{}";
    public string ExtenderAgentsJson { get; set; } = "[]";
    public string DetailJson { get; set; } = "{}";
}

public sealed class OrbitSignal
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? PlatformCheckId { get; set; }
    public string SignalKey { get; set; } = string.Empty;
    public string Severity { get; set; } = "Amber";
    public string Status { get; set; } = "Open";
    public string Title { get; set; } = string.Empty;
    public string? RecommendedAction { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
}

public sealed class OrbitAccountMetricDaily
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ConnectionId { get; set; }
    public DateOnly MetricDate { get; set; }
    public string SourcePlatform { get; set; } = "SnowAtlas";
    public int TotalDeviceCount { get; set; }
    public int ActiveDeviceCount { get; set; }
    public int StaleDeviceCount { get; set; }
    public decimal? TechHealthScore { get; set; }
    public decimal? EngagementScore { get; set; }
    public string BreakdownJson { get; set; } = "{}";
    /// <summary>ORBIT's scored reading for the day (band, fixes, Extender states), as ORBIT saved it (db/060). Read only from SAMSync.</summary>
    public string? HealthJson { get; set; }
}

// =============================================================================
// platform.* entities
// =============================================================================

public sealed class PlatformOutboxEvent
{
    public Guid Id { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public string EventType { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string Status { get; set; } = "Pending";
    public int RetryCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAt { get; set; }
    /// <summary>db/147: when a Pending event that failed may be tried again.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }
}

/// <summary>Issue #30 (db/063): something that happened in the app, for event rules. Written in the same save as the change.</summary>
public sealed class PlatformAppEvent
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public Guid? AccountId { get; set; }
    public string PayloadJson { get; set; } = "{}";
    /// <summary>Set only for events found by the engine's time scan (renewal due, task overdue), so each is raised once.</summary>
    public string? DedupeKey { get; set; }
    /// <summary>The rule whose run made the change, so it never retriggers itself.</summary>
    public Guid? CausedByRuleId { get; set; }
    /// <summary>How many rule runs led to this event; the engine stops at AppEvents.MaxDepth.</summary>
    public int Depth { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAt { get; set; }
}

public sealed class PlatformNotification
{
    public Guid Id { get; set; }
    public Guid RecipientUserId { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public string EventType { get; set; } = string.Empty;
    public string? DedupeKey { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? DeepLinkUrl { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public string DeliveryLogsJson { get; set; } = "[]";
    /// <summary>Issue #703: its email was held for the daily digest and hasn't gone in one yet.</summary>
    public bool DigestPending { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformGeneratedFile
{
    public Guid Id { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public Guid? AccountId { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public string ArtifactType { get; set; } = "HealthcheckPdf";
    public string Status { get; set; } = "Queued";
    public int ProgressPct { get; set; }
    public string? BlobUri { get; set; }
    public string? SecondaryBlobUri { get; set; }
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class PlatformAutomationJobRun
{
    public Guid Id { get; set; }
    public string JobName { get; set; } = string.Empty;
    public string TargetApp { get; set; } = "platform";
    public string TriggerSource { get; set; } = "Schedule";
    public string Status { get; set; } = "Running";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public string SummaryJson { get; set; } = "{}";
    public Guid? RuleId { get; set; }
}

public sealed class PlatformSyncWatermark
{
    public Guid Id { get; set; }
    public string IntegrationName { get; set; } = string.Empty;
    public string? RunId { get; set; }
    public string Status { get; set; } = "Idle";
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? LastSuccessfulSyncAt { get; set; }
    public int RetrievedRecordCount { get; set; }
    public int UpsertedRecordCount { get; set; }
    public string? ErrorDetails { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformAutomationRule
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TargetApp { get; set; } = "samsync";
    public string JobKey { get; set; } = "custom.rule";
    public string TriggerType { get; set; } = "Schedule";
    public int ScheduleIntervalMinutes { get; set; } = 60;
    /// <summary>Issue #292 (db/053): when set, decides the schedule instead of the interval.</summary>
    public string? ScheduleCron { get; set; }
    public string? TriggerEventType { get; set; }
    public string ConditionsJson { get; set; } = "{}";
    public string ActionsJson { get; set; } = "[]";
    public bool IsEnabled { get; set; } = true;
    public bool IsBuiltIn { get; set; }
    /// <summary>Issue #465 (db/082): runs allowed in any hour, whatever starts them. A manual Run now is not limited.</summary>
    public int MaxRunsPerHour { get; set; } = DefaultMaxRunsPerHour;
    public const int DefaultMaxRunsPerHour = 60;
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastRunStatus { get; set; }
    public string? CreatedByEmail { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedApiClient
{
    public Guid Id { get; set; }
    /// <summary>A server monitor's sign-in (db/158): the one server it may report for. Null for every other client.</summary>
    public string? ServerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string SecretPrefix { get; set; } = string.Empty;
    public string SecretHash { get; set; } = string.Empty;
    public string PermissionsJson { get; set; } = "{}";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public string? LastUsedIp { get; set; }
    public string? CreatedByEmail { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SamCalendarScheduleRule
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string EventType { get; set; } = "Healthcheck";
    public string CadenceType { get; set; } = "Annual";
    public int? CustomIntervalDays { get; set; }
    public string AnchorSource { get; set; } = "RenewalDate";
    public int OffsetDays { get; set; }
    public int HorizonMonths { get; set; } = 24;
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

public sealed class SamCalendarRuleAccountSetting
{
    public Guid Id { get; set; }
    public Guid RuleId { get; set; }
    public Guid AccountId { get; set; }
    public bool IsOmitted { get; set; }
    public DateOnly? CustomAnchorDate { get; set; }
    public int StaggerOffsetDays { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>db/118: what one of our services gives a customer. An admin types these in ORBIT; Sync only reads them.</summary>
public sealed class SamService
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>What happens if the customer never answers: Renews, Stops or Ask.</summary>
    public string IfSilent { get; set; } = "Ask";
    /// <summary>How much notice they have to give. Null: nobody has said.</summary>
    public int? NoticeAmount { get; set; }
    /// <summary>days, working days or months.</summary>
    public string NoticeUnit { get; set; } = "days";
    /// <summary>Months between reviews. 0: no reviews.</summary>
    public int ReviewMonths { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class SamCalendarEvent
{
    public Guid Id { get; set; }
    public Guid? RuleId { get; set; }
    public Guid AccountId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string EventType { get; set; } = "Healthcheck";
    public DateOnly ScheduledDate { get; set; }
    public int OccurrenceIndex { get; set; }
    public string Status { get; set; } = "Planned";
    public bool IsDateOverridden { get; set; }
    public string Notes { get; set; } = string.Empty;
    /// <summary>db/118: the time, how long it lasts, who runs it, who's invited and the link to join. Empty until somebody books it.</summary>
    public DateTimeOffset? StartsAt { get; set; }
    public int? DurationMinutes { get; set; }
    public Guid? OrganiserUserId { get; set; }
    public string Attendees { get; set; } = string.Empty;
    public string? JoinUrl { get; set; }
    /// <summary>Set when somebody deletes a meeting a rule planned, so the rule doesn't plan it again.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

public sealed class SharedPageOverride
{
    public string AppKey { get; set; } = "samsync";
    public string RoutePath { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string CustomHtml { get; set; } = string.Empty;
    public string? LayoutJson { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedCustomPage
{
    public string AppKey { get; set; } = "samsync";
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string HtmlContent { get; set; } = string.Empty;
    public string? LayoutJson { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SharedImpersonationHandoff
{
    public Guid Id { get; set; }
    public string Nonce { get; set; } = string.Empty;
    public Guid AdminUserId { get; set; }
    public Guid TargetUserId { get; set; }
    public string TargetApp { get; set; } = "samsync";
    public Guid ImpersonationSessionId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Issue #148: a set-your-password or reset link. Only the SHA-256 of the token is kept; the token itself is only ever in the email.</summary>
public sealed class SharedPasswordLink
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public string Purpose { get; set; } = "reset";
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>Issue #138: an address that unsubscribed from Sync mailing lists (lower case). It is left out of every later list.</summary>
public sealed class SharedContactSuppression
{
    public string Email { get; set; } = string.Empty;
    public Guid? ContactId { get; set; }
    public string Source { get; set; } = "Unsubscribe link";
    /// <summary>How the contact asked staff (db/115): Phone, Email, In person or Other. Set only when Source is Staff.</summary>
    public string? Channel { get; set; }
    public string? Note { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Issue #553 (db/138): one NPS or CSAT answer from a contact. Sync records answers; it sends no surveys.</summary>
public sealed class SharedContactSurveyResponse
{
    public static readonly string[] Types = ["NPS", "CSAT"];

    /// <summary>The range check db/138 makes: NPS 0 to 10, CSAT 1 to 5. Null when the answer is fine.</summary>
    public static string? ScoreError(string? type, int? score) => type switch
    {
        "NPS" => score is >= 0 and <= 10 ? null : "An NPS score is a whole number from 0 to 10.",
        "CSAT" => score is >= 1 and <= 5 ? null : "A CSAT score is a whole number from 1 to 5.",
        _ => "Survey type must be NPS or CSAT.",
    };

    public Guid Id { get; set; }
    /// <summary>Empty once the answer is anonymised (issue #580, db/140); AccountId then says whose it was.</summary>
    public Guid? ContactId { get; set; }
    public Guid? AccountId { get; set; }
    public string SurveyType { get; set; } = "NPS";
    public int Score { get; set; }
    public string? Comment { get; set; }
    public DateOnly RespondedOn { get; set; }
    public string Source { get; set; } = "Manual";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class PlatformConnectionSecret
{
    public Guid ConnectionId { get; set; }
    public byte[] Ciphertext { get; set; } = [];
    public byte[] Nonce { get; set; } = [];
    public byte[] AuthTag { get; set; } = [];
    public string EncryptionAlg { get; set; } = "AES-256-GCM";
    public int KeyVersion { get; set; } = 1;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformConnectorTestLog
{
    public Guid Id { get; set; }
    public Guid? ConnectionId { get; set; }
    public string PlatformType { get; set; } = string.Empty;
    public string TestMode { get; set; } = "Saved";
    public string Status { get; set; } = string.Empty;
    public int? HttpStatusCode { get; set; }
    public int LatencyMs { get; set; }
    public string? Message { get; set; }
    public string? TriggeredBy { get; set; }
    public DateTimeOffset TestedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Issue #403 (db/068): one import applied from the Admin console, kept so it can be undone.</summary>
public sealed class PlatformBulkImportBatch
{
    public Guid Id { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public Guid? ActorUserId { get; set; }
    public int CreatedCount { get; set; }
    public int UpdatedCount { get; set; }
    public int SkippedCount { get; set; }
    /// <summary>Each record created or changed: its id, the fields' values before (none for a created record) and after.</summary>
    public string ChangesJson { get; set; } = "[]";
    public DateTimeOffset AppliedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UndoneAt { get; set; }
    public Guid? UndoneByUserId { get; set; }
}

/// <summary>Issue #451 (db/078): one "Poll all now" run, done in the background by DatasetPollRunWorker.</summary>
public sealed class PlatformDatasetPollRun
{
    public Guid Id { get; set; }
    /// <summary>queued, running, finished or failed.</summary>
    public string Status { get; set; } = "queued";
    public Guid? ActorUserId { get; set; }
    public string TriggeredBy { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? HeartbeatAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>Issue #451 (db/078): one data set in a poll run, in polling order.</summary>
public sealed class PlatformDatasetPollRunItem
{
    public Guid RunId { get; set; }
    public int Position { get; set; }
    public Guid DatasetId { get; set; }
    public string? DatasetKey { get; set; }
    public Guid? ConnectionId { get; set; }
    /// <summary>queued, running, succeeded, failed or skipped.</summary>
    public string Status { get; set; } = "queued";
    public int RecordCount { get; set; }
    public string? Message { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

public sealed class ServiceNowCodeMapping
{
    public string Field { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
}

/// <summary>
/// Whether and when ORBIT may add ServiceNow requests by itself (db/069), one row per ServiceNow connection. No row means off.
/// The Admin console writes it, ORBIT reads it.
/// </summary>
public sealed class ServiceNowAutoRaise
{
    // KEEP IN STEP: the check in db/069, KINDS in admin-frontend's autoRaise.ts, and Key in ORBIT's TechHealth.cs
    public static readonly string[] AllKinds = ["extender", "extender-release", "connector", "agents", "coverage", "arriving"];

    public Guid ConnectionId { get; set; }
    public bool IsOn { get; set; }
    /// <summary>Only problems found after this are raised.</summary>
    public DateTimeOffset? SwitchedOnAt { get; set; }
    public Guid? SwitchedOnByUserId { get; set; }
    public bool AllCustomers { get; set; } = true;
    public Guid[] AccountIds { get; set; } = [];
    public bool IncludeAmber { get; set; }
    public string[] Kinds { get; set; } = AllKinds;
    public int ReadingsBeforeRaising { get; set; } = 2;
    public int MaxPerCustomerPerDay { get; set; } = 2;
    public int MaxPerDay { get; set; } = 10;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

public sealed class PlatformOutboundSyncJob
{
    public Guid Id { get; set; }
    public Guid ConnectionId { get; set; }
    public string SourceApp { get; set; } = string.Empty;
    public string EntityTable { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Operation { get; set; } = "Create";
    public string? ExternalId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string Status { get; set; } = "Pending";
    public int RetryCount { get; set; }
    public int MaxRetries { get; set; } = 5;
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public string? LastError { get; set; }
    public string? ResponseJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAt { get; set; }
}

public sealed class SamCustomReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Visibility { get; set; } = "Shared";
    public string PagesJson { get; set; } = "[]";
    public Guid? CreatedByUserId { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public Guid? UpdatedByUserId { get; set; }
    public string UpdatedByName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Issue #682: the view shared.licence_position_drift (db/128): where a publisher's shortfall has grown.</summary>
public sealed class SharedLicenceDrift
{
    public Guid AccountId { get; set; }
    public string Publisher { get; set; } = string.Empty;
    public int Shortfall { get; set; }
    public int WasShortfall { get; set; }
}

/// <summary>Issue #682: a renewal risk factor somebody marked as known (db/155). It stays hidden while Facts are unchanged.</summary>
public sealed class SharedRiskFactorKnown
{
    public Guid AccountId { get; set; }
    public string Factor { get; set; } = string.Empty;
    public string Facts { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public Guid? MarkedByUserId { get; set; }
    public DateTimeOffset MarkedAt { get; set; }
}
