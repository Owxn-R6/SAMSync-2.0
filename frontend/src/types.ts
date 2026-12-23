export type RoleName = 'Admin' | 'Lead' | 'Consultant' | 'Support' | 'CJT' | 'ReadOnly';

export interface ImpersonationInfo {
  impersonatedByUserId: string;
  impersonatedByEmail: string;
  impersonatedByFullName: string;
  impersonatedByRole: RoleName;
  impersonationSessionId: string;
}

export interface AuthUser {
  id: string;
  email: string;
  fullName: string;
  role: RoleName;
  teamName?: string | null;
  mustChangePassword: boolean;
  mode: 'authenticated' | 'local_demo';
  impersonation?: ImpersonationInfo | null;
}

export interface ImpersonationLogEntry {
  id: string;
  action: 'ImpersonationStarted' | 'ImpersonationStopped';
  impersonationSessionId: string;
  adminUserId: string;
  adminFullName: string;
  adminEmail: string;
  targetUserId: string;
  targetFullName: string;
  targetEmail: string;
  targetRole: RoleName;
  reason?: string | null;
  stopReason?: string | null;
  occurredAt: string;
}

export interface AccessRequestRecord {
  id: string;
  fullName: string;
  email: string;
  teamName?: string | null;
  requestedRole: RoleName;
  justification?: string | null;
  status: 'Pending' | 'Approved' | 'Declined';
  reviewedAt?: string | null;
  reviewNote?: string | null;
  createdAt: string;
}

export interface AdminAlertNotification {
  id: string;
  title: string;
  message: string;
  createdAt: string;
}

export interface AccessRequestsResponse {
  pendingCount: number;
  requests: AccessRequestRecord[];
  passwordResetAlerts: AdminAlertNotification[];
}

export interface ApproveAccessResponse {
  requestId: string;
  userId: string;
  email: string;
  fullName: string;
  assignedRole: RoleName;
  temporaryPassword: string;
}

export type HealthStatus = 'Green' | 'Amber' | 'Red';

export interface Account {
  id: string;
  name: string;
  customerType: 'Platform' | 'Intelligence' | 'Consultancy only';
  platform: string;
  platformLocation: string;
  isManagedService: boolean;
  managedServiceType?: string;
  renewalDate?: string;
  deviceCount: number;
  serviceNowId?: string;
  isHotCustomer: boolean;
  hotEscalationLevel?: string;
  /** When the current HOT spell started (ISO 8601). Empty when not HOT or not recorded. */
  hotSince?: string;
  /** Why the customer is HOT: required when making them HOT. */
  hotReason?: string;
  /** Only sent when removing HOT: how it was resolved. */
  hotResolution?: string;
  samSupportOwner: string;
  intelligenceAnalyst: string;
  l3Escalation: string;
  itxmSpecialist: string;
  accountManager: string;
  /** Read-only. Set when the account manager was set by hand in SAMSync or ORBIT; ServiceNow then leaves it alone. */
  accountManagerSetLocallyAt?: string | null;
  /** Read-only. The Customer Journey (CJT) contact, set in ORBIT. */
  cjtContact?: string | null;
  primaryContactId?: string;
  billingSchedule: string;
  vendors: string;
  includeAmsInReports: boolean;
  enableTier2Uploads: boolean;
  archiveMachines: boolean;
  saasReporting: boolean;
  /** Retired when the customer left the service. Its data is kept for reporting. Only the retire and reinstate actions change these. */
  isRetired?: boolean;
  retiredAt?: string | null;
  retiredBy?: string | null;
  retiredReason?: string | null;
}

export interface AccountContact {
  id: string;
  accountId: string;
  fullName: string;
  email: string;
  applicationUsername: string;
  applicationRole: string;
  accountPermission:
    | 'Viewer'
    | 'Viewer with reports'
    | 'User'
    | 'Administrator'
    | 'System Administrator'
    | 'Licensing Administrator';
  inviteDate: string;
  lastActivityDate: string;
  flagOnHealthcheck: boolean;
  isLeadContact: boolean;
  serviceNowId?: string;
  /** One of STAKEHOLDER_ROLES, or '' when not mapped. */
  stakeholderRole?: string;
  /** One of INFLUENCE_LEVELS, or ''. */
  influence?: string;
  /** Read-only, from the API: 'Main' (ServiceNow's primary contact, else the lead), 'Backup' (the most recently changed of the rest) or ''. */
  contactRole?: 'Main' | 'Backup' | '';
}

export interface AccountProduct {
  id: string;
  accountId: string;
  accountName: string;
  productName: string;
  productSet: string;
  productVendor: string;
  orderReference: string;
  schedule: string;
  renewalId?: string;
  passedAggregationTest: boolean;
  passedPortalTest: boolean;
  testingNote: string;
}

export interface RenewalProductAllocation {
  productId: string;
  licenseCount: number;
}

export interface AccountRenewal {
  id: string;
  accountId: string;
  accountName: string;
  billingSchedule: string;
  dealLength: string;
  startDate: string;
  endDate: string;
  licenseCount: number;
  expired: boolean;
  noticeServed: boolean;
  note: string;
  applicableProductIds: string[];
  productAllocations: RenewalProductAllocation[];
  /** Issue #136: the accountable SAMSync user's id, or empty. */
  ownerUserId?: string;
  /** The owner's name. Read-only. */
  ownerName?: string;
  nextAction?: string;
  /** yyyy-MM-dd, or empty. */
  nextActionDue?: string;
  outcome?: RenewalOutcome;
}

/** Issue #136: how a renewal ended up, or Open while it's being worked. */
export const RENEWAL_OUTCOMES = ['Open', 'Renewed', 'At risk', 'Lost', 'Deferred'] as const;
export type RenewalOutcome = (typeof RENEWAL_OUTCOMES)[number];

/** A renewal whose follow-up still matters: it has a due next action and isn't settled. */
export const renewalNeedsFollowUp = (r: AccountRenewal): boolean =>
  !!r.nextActionDue && (r.outcome ?? 'Open') !== 'Renewed' && r.outcome !== 'Lost';
export interface DataQualityReport {
  total: number;
  checks: { key: string; label: string; count: number; items: { id: string; name: string; link: string }[] }[];
}

export interface ConsultancyProject {
  id: string;
  projectName: string;
  accountId: string;
  accountName: string;
  consultant: string;
  ownerName: string;
  status: 'New' | 'In Progress' | 'Awaiting Sign-Off' | 'Completed';
  workType: 'Healthcheck' | 'Implementation' | 'Migration' | 'Scoping' | 'Upgrade';
  estimatedHours: number;
  chargeable: boolean;
  invoiced: boolean;
  revenue: number;
  grossProfit: number;
  orderReference: string;
  purchaseOrderReference: string;
  statementOfWorkName: string;
  bookedDate: string;
  description: string;
}

export interface ConsultancyTask {
  id: string;
  projectId: string;
  projectName: string;
  taskName: string;
  status: 'New' | 'In Progress' | 'Completed';
  estimatedHours: number;
  bookedDate: string;
  assignedTo: string;
}

export interface DocumentSections {
  includeCoverLogo: boolean;
  includeSignOff: boolean;
  includeCustomerOverview: boolean;
  includeSnowServers: boolean;
  includeSmaccSettings: boolean;
  includeAtlasPlatformSettings: boolean;
  includeCurrencyManagement: boolean;
  includeSimConnectors: boolean;
  includeUsers: boolean;
  includeSnowAgents: boolean;
  includeAdditionalModules: boolean;
  includeHealthcheckAdvice: boolean;
  includePlatformUtilisation: boolean;
}

export interface DocumentProjectTask {
  id: string;
  taskName: string;
  version: string;
  taskStatus: 'New' | 'Ongoing' | 'Completed' | 'Cancelled';
}

export interface DocumentRecommendation {
  id: string;
  severity:
    | 'PRIORITY IMPROVEMENTS REQUIRED'
    | 'ENHANCED UTILISATION OPPORTUNITIES'
    | 'BEST PRACTICE ADJUSTMENTS';
  comment: string;
}

export interface DocumentCurrency {
  id: string;
  currencyName: string;
  description: string;
  currencyRate: number;
  isBaseCurrency: boolean;
  healthcheckState: HealthStatus;
  comment: string;
}

export interface DocumentContactImport {
  id: string;
  importName: string;
  importFile: string;
  status: 'Pending' | 'Processing' | 'Complete' | 'Failed';
  importedRecords: number;
  failedRecords: number;
}

export interface DocumentAgent {
  id: string;
  agentName: string;
  operatingSystem: 'Windows' | 'Mac' | 'Linux' | 'Unix' | 'Other';
  endpointAddress: string;
  agentVersion: string;
  loggingLevel: string;
  cloudAppMetering: boolean;
  // Detail record fields for the buildsheet (all optional, printed as typed).
  siteName?: string;
  proxyAddress?: string;
  sslCertificate?: string;
  sslVerify?: boolean;
  meteringDays?: string;
  meteringTimings?: string;
  includeLocations?: string;
  includeFileTypes?: string;
  excludeLocations?: string;
  additionalPackages?: string;
  installationsCount?: number;
}

// KEEP IN STEP: the PDF generator maps these tab fields (and SamDocument's sign-off,
// overview, agents and projectTasks fields) onto template tags in
// backend/SamSyncOrbit.Documents/DocumentTabContentProjector.cs. Rename a field there too.
export interface SmaccSettings {
  portalUrl: string;
  portalAuthMethod: 'SSO' | 'User Accounts';
  adDeviceDiscovery: boolean;
  adUserDiscovery: boolean;
  adDiscoveryPeriodDays: number;
  cloudAppMetering: boolean;
  complianceCleanupActive: boolean;
  complianceCleanupMonths: number;
  deviceQuarantineActive: boolean;
  deviceQuarantineDays: number;
  deviceQuarantineDeleteActive: boolean;
  deviceQuarantineDeleteDays: number;
  userQuarantineActive: boolean;
  userQuarantineDays: number;
  userQuarantineDeleteActive: boolean;
  userQuarantineDeleteDays: number;
  quarantineAction: 'Delete' | 'Inactive' | 'Archive';
}

export interface AtlasSettings {
  portalAuthMethod: 'SSO' | 'User Accounts';
  externalAccess: string;
  saveIncompleteLicenses: boolean;
  licenseExternalIdUsed: boolean;
  allowlistFileExtensions: string;
  denylistFileExtensions: string;
  enableAtlassianIntegration: boolean;
  adDiscoveryPeriodDays: number;
  deviceQuarantineDays: number;
  deviceQuarantineDeleteAction: 'Delete' | 'Inactive' | 'Archive';
  deviceQuarantineDeleteActive: boolean;
  daysBeforeRemovingInactiveDatacentres: number;
  userQuarantineDays: number;
  userQuarantineDeleteDays: number;
  userQuarantineDeleteActive: boolean;
  historicSoftwareUsageMeteringMonths: number;
}

/** Issue #137: a document's review state and sign-off. */
export interface DocumentReview {
  status: 'In review' | 'Changes requested' | 'Approved';
  submittedBy?: string | null;
  submittedByUserId?: string | null;
  submittedAt?: string | null;
  reviewedBy?: string | null;
  reviewedAt?: string | null;
  note?: string | null;
  snapshotId?: string | null;
}

export interface SamDocument {
  id: string;
  documentName: string;
  accountId: string;
  accountName: string;
  projectId: string;
  projectName: string;
  consultant: string;
  documentDate: string;
  status: 'Draft' | 'Final';
  format:
    | 'Classic Snow BuildSheet'
    | 'Classic Snow Healthcheck'
    | 'Atlas Buildsheet'
    | 'Atlas Healthcheck'
    | 'Standard Consultancy'
    | 'Statement of Work'
    | 'ORBIT QBR Pack'
    | 'Custom';
  templateId?: string | null;
  customFieldsJson?: string;
  frozenSnapshotId?: string | null;
  /** Issue #137: review state and sign-off. Read-only; changed through the review endpoints. */
  review?: DocumentReview | null;
  generatedFileName: string;
  orderReference: string;
  purchaseOrderNumber: string;
  scopeOfWorkName: string;
  detailsOfWork: string;
  daysInBusinessHours: number;
  daysOutOfHours: number;
  totalConsultancyDays: number;
  overviewInventoriedDevices: number;
  overviewLicensedDevices: number;
  overviewRenewalDate: string;
  overviewSupportCases12M: number;
  sections: DocumentSections;
  projectTasks: DocumentProjectTask[];
  recommendations: DocumentRecommendation[];
  currencies: DocumentCurrency[];
  contactImports: DocumentContactImport[];
  agents: DocumentAgent[];
  smaccSettings: SmaccSettings;
  atlasSettings: AtlasSettings;
  /** Template fields with no other home, keyed by template tag. See data/templateFieldGroups.ts. */
  templateFields: Record<string, string>;
  /** Guided-question answers (#202) that switch template blocks on/off and fill {{answers.key}}. */
  answers?: Record<string, string | string[]>;
}

export interface CustomFieldDefinition {
  key: string;
  label: string;
  fieldType: string;
  defaultValue?: string | null;
  required: boolean;
  options?: string[] | null;
  /** A guided question: saved in SamDocument.answers, not in customFieldsJson. */
  answer?: boolean;
  /** The questions form only asks when this matches. */
  showWhen?: ShowWhenRule | null;
}

/** Matches backend ShowWhenRule. */
export interface ShowWhenRule {
  field?: string | null;
  op?: string | null;
  value?: string | null;
  values?: string[] | null;
  all?: ShowWhenRule[] | null;
  any?: ShowWhenRule[] | null;
}

export interface PublishedTemplateSummary {
  id: string;
  templateKey: string;
  name: string;
  documentType: string;
  targetApp: string;
  description: string;
  themeId?: string | null;
  version: number;
  isDefault: boolean;
  customFields: CustomFieldDefinition[];
  publishedAt?: string | null;
}

export interface DocumentTocEntry {
  index: number;
  id: string;
  title: string;
  moduleKey: string;
}

export interface DocumentPreviewResponse {
  renderedHtml: string;
  tocEntries: DocumentTocEntry[];
  missingFields: string[];
  templateId: string;
  templateName: string;
}

export interface DocumentSnapshotSummary {
  id: string;
  versionNumber: number;
  /** major.minor, e.g. "1.2". */
  versionLabel?: string;
  /** Why a new version was started after a Final. */
  changeReason?: string | null;
  status: 'Draft' | 'Final';
  isFrozen: boolean;
  createdAt: string;
  createdByEmail?: string | null;
  pdfSizeBytes?: number | null;
  templateId?: string | null;
  title?: string;
}

export interface GeneratePdfResponse {
  snapshotId: string;
  documentId: string;
  versionNumber: number;
  versionLabel?: string;
  status: 'Draft' | 'Final';
  isFrozen: boolean;
  templateId?: string | null;
  pdfSizeBytes?: number | null;
  createdAt: string;
  createdByEmail?: string | null;
  downloadUrl: string;
}

export interface MasterServer {
  id: string;
  serverName: string;
  accountId: string;
  accountName: string;
  owner: 'Softcat Owned' | 'Customer Owned';
  purpose: 'SLM' | 'Snow Inventory Server' | 'Snow DB' | 'Snow Gateway' | 'SIM' | 'Snow Extender';
  applicationVersion: string;
  operatingSystem: string;
  cpuSpec: string;
  ramGb: number;
  diskStorageSummary: string;
  backupMethod: 'Druva' | 'Local' | 'No Backups';
  backupFrequency: string;
  backupRetentionPeriod: string;
  hardwareSpecStatus: HealthStatus;
  hardwareSpecComment: string;
  applicationVersionStatus: HealthStatus;
  applicationVersionComment: string;
  cpuUsagePercent: number;
  ramUsageGb: number;
  drives: { driveName: string; totalGb: number; freeGb: number }[];
  services: { serviceName: string; status: 'Running' | 'Stopped' }[];
  automations: {
    automationName: string;
    lastRunStatus: 'Success' | 'Warning' | 'Failed';
    lastRunTime: string;
  }[];
}

/** Issue #141: an AI summary of a ServiceNow case. Advisory only. */
export interface CaseAiSummary {
  status: 'Pending' | 'Ready' | 'Failed';
  generatedAt?: string | null;
  /** ServiceNow updated the case after the summary was made. */
  stale: boolean;
  /** Someone asked for a new summary and it hasn't run yet. */
  queued: boolean;
  error?: string | null;
  summary?: {
    what_has_been_done: string[];
    next_actions: { action: string; priority: 'High' | 'Medium' | 'Low' }[];
    waiting_on: 'Us' | 'Customer' | 'Vendor' | 'Unknown';
    risk: { level: 'Low' | 'Medium' | 'High'; reason: string };
    key_facts: string[];
    /** "Category > Subcategory" from the fixed list. Missing on summaries made before categories. */
    category?: string;
  } | null;
}

export interface SupportCase {
  id: string;
  caseNumber: string;
  serviceNowId: string;
  accountId: string;
  accountName: string;
  /** The customer's own reference, from ServiceNow. Read-only. */
  customerReference?: string;
  contactName: string;
  assignedUser: string;
  /** The linked SAMSync user, when the assignee is one. Read-only. */
  assignedUserId?: string | null;
  isActive: boolean;
  priority: 'P1' | 'P2' | 'P3' | 'P4';
  state: 'Open' | 'Awaiting Customer' | 'Resolved' | 'Closed';
  /** Issue #141: support category from GET /cases/categories, set by the AI summary or a user. */
  category: string;
  subcategory: string;
  /** Who set the category: the AI summary or a user (whose choice the AI never changes). */
  categorySetBy?: 'AI' | 'User' | null;
  shortDescription: string;
  description: string;
  closeNotes: string;
  openedBySnId: string;
  openedAt: string;
  createdOnSn: string;
  updatedOnSn: string;
  /** When the case was last actioned (ISO, UTC): ServiceNow's last update, else SAMSync's last save. Read-only. */
  lastUpdatedAt?: string;
  /** Raised with a vendor (e.g. Flexera): no ServiceNow ID or "Updated On SN", never pushed to ServiceNow. */
  isVendorCase: boolean;
  /** Issue #141: the latest AI summary, if any. Read-only. */
  aiSummary?: CaseAiSummary | null;
  /** Where the case came from: ServiceNow, Flexera, Internal, ... Read-only. */
  caseSource?: string;
  resolvedAt?: string;
  closedAt?: string;
}

/** The mapping page's select value for "create a new customer from this ServiceNow account". */
export const NEW_ACCOUNT_FROM_MAPPING = '__new__';

export interface ServiceNowAccountMapping {
  id: string;
  serviceNowAccountName: string;
  serviceNowId: string;
  mappedAccountId?: string;
  mappedAccountName?: string;
  status: 'Pending' | 'Mapped' | 'Ignored';
  firstSeen: string;
  lastSeen: string;
  /** Request only: create a new SAMSync customer from this ServiceNow account and map it. */
  createAccount?: boolean;
}

export interface AppUser {
  id: string;
  fullName: string;
  email: string;
  role: RoleName;
  teamName?: string | null;
  specialties?: string | null;
  serviceNowId?: string;
  isActive: boolean;
}

export interface CreateUserPayload {
  fullName: string;
  email: string;
  role: RoleName;
  teamName?: string | null;
  specialties?: string | null;
  serviceNowId?: string | null;
  isActive: boolean;
  temporaryPassword?: string | null;
  mustChangePassword?: boolean;
}

export interface UpdateUserPayload {
  fullName: string;
  email: string;
  role: RoleName;
  teamName?: string | null;
  specialties?: string | null;
  serviceNowId?: string | null;
  isActive: boolean;
}

export interface CreateUserResponse {
  user: AppUser;
  temporaryPassword: string;
}

export interface NoteAttachment {
  id: string;
  fileName: string;
  fileSizeBytes: number;
  contentType: string;
  dataUrl: string;
}

export interface AccountActivity {
  id: string;
  accountId: string;
  type: string;
  /** yyyy-MM-dd */
  date: string;
  attendees: string;
  summary: string;
  outcome: string;
  followUpDate?: string | null;
  followUpOwner?: string | null;
  followUpDone: boolean;
  authorName: string;
  canEdit: boolean;
}

export interface TimelineNote {
  id: string;
  entityType: 'Account' | 'Project' | 'Case' | 'Renewal';
  entityId: string;
  authorName: string;
  authorRole: RoleName;
  body: string;
  createdAt: string;
  attachments: NoteAttachment[];
}

/** One spell a customer was HOT (GET /api/accounts/hot-history). */
export interface HotCustomerPeriod {
  id: string;
  accountId: string;
  accountName: string;
  startedAt: string | null;
  endedAt: string | null;
  levelAtStart: string | null;
  reason: string | null;
  resolution: string | null;
  startedBy: string;
  endedBy: string;
  durationDays: number | null;
}

export interface PageOverride {
  routePath: string;
  title: string;
  description: string;
  customHtml: string;
  updatedBy: string;
  updatedAt: string;
}

export interface CustomPage {
  slug: string;
  title: string;
  description: string;
  htmlContent: string;
  updatedBy: string;
  updatedAt: string;
}

export interface NotificationItem {
  id: string;
  sourceApp: string;
  eventType: string;
  title: string;
  message: string;
  deepLinkUrl?: string | null;
  isRead: boolean;
  readAt?: string | null;
  createdAt: string;
}

export interface NotificationSummary {
  unreadCount: number;
  totalCount: number;
}

export interface NotificationPreferences {
  inApp: boolean;
  email: boolean;
  teams: boolean;
  morningSummaryEnabled: boolean;
}

export type NotificationAudience = 'all' | 'users' | 'roles';

export interface AdminSendNotificationPayload {
  audience: NotificationAudience;
  recipientUserIds?: string[];
  recipientRoles?: string[];
  title: string;
  message: string;
  deepLinkUrl?: string | null;
  channels?: string[];
}

export interface AdminSendNotificationResponse {
  eventId: string;
  audience: string;
  deliveredCount: number;
  processedCount: number;
}

export type AutomationActionType =
  | 'notify'
  | 'mark_expired_renewals'
  | 'spawn_tasks'
  | 'project_chaser'
  | 'project_closer'
  | 'sync_watermark';

export interface AutomationActionStep {
  type: AutomationActionType;
  label?: string;
  title?: string;
  message?: string;
  audience?: 'all' | 'roles';
  roles?: string[];
  deepLinkUrl?: string;
  integrationName?: string;
}

export interface AutomationRule {
  id: string;
  name: string;
  description?: string | null;
  targetApp: 'samsync' | 'orbit' | 'platform';
  jobKey: string;
  triggerType: 'Schedule' | 'Event' | 'Manual';
  scheduleIntervalMinutes: number;
  triggerEventType?: string | null;
  conditionsJson: string;
  actionsJson: string;
  isEnabled: boolean;
  isBuiltIn: boolean;
  lastRunAt?: string | null;
  lastRunStatus?: string | null;
  createdByEmail?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface AutomationJobRun {
  id: string;
  jobName: string;
  targetApp: string;
  triggerSource: string;
  status: string;
  startedAt: string;
  finishedAt?: string | null;
  summaryJson: string;
}

export interface SyncWatermark {
  id: string;
  integrationName: string;
  runId?: string | null;
  status: string;
  lastAttemptAt?: string | null;
  lastSuccessfulSyncAt?: string | null;
  retrievedRecordCount: number;
  upsertedRecordCount: number;
  errorDetails?: string | null;
  updatedAt: string;
}

export interface AutomationOverviewResponse {
  engineConfigured: boolean;
  visualWorkflowUrl?: string | null;
  rules: AutomationRule[];
  runs: AutomationJobRun[];
  watermarks: SyncWatermark[];
}

export interface SaveAutomationRulePayload {
  name: string;
  description?: string | null;
  targetApp: 'samsync' | 'orbit' | 'platform';
  jobKey?: string;
  triggerType: 'Schedule' | 'Event' | 'Manual';
  scheduleIntervalMinutes: number;
  triggerEventType?: string | null;
  conditionsJson: string;
  actionsJson: string;
  isEnabled: boolean;
}

export type ApiPermissionLevel = 'none' | 'read' | 'write' | 'admin';

export interface ApiResourceDescriptor {
  key: string;
  label: string;
  description: string;
  supportsWrite: boolean;
  supportsDelete: boolean;
}

export interface ApiClientSummary {
  id: string;
  name: string;
  description: string;
  clientId: string;
  secretPrefix: string;
  permissions: Record<string, ApiPermissionLevel>;
  scopes: string[];
  isActive: boolean;
  expiresAt?: string | null;
  lastUsedAt?: string | null;
  lastUsedIp?: string | null;
  createdByEmail: string;
  createdAt: string;
  updatedAt: string;
}

export interface SaveApiClientPayload {
  name: string;
  description?: string | null;
  permissions: Record<string, ApiPermissionLevel>;
  isActive: boolean;
  expiresAt?: string | null;
}

export interface ApiClientSecretResult {
  client: ApiClientSummary;
  clientId: string;
  clientSecret: string;
}

export type CalendarEventType =
  | 'LicenseEnd'
  | 'Renewal'
  | 'Consultancy'
  | 'ConsultancyTask'
  | 'Healthcheck'
  | 'QBR'
  | 'Reminder'
  | 'Custom';

export type CalendarRuleEventType = 'Healthcheck' | 'QBR' | 'Reminder' | 'Consultancy' | 'Custom';
export type CalendarCadenceType = 'Quarterly' | 'SemiAnnual' | 'Annual' | 'CustomDays';
export type CalendarAnchorSource = 'RenewalDate' | 'LicenseEndDate' | 'Manual';
export type CalendarEventStatus = 'Planned' | 'Confirmed' | 'Completed' | 'Cancelled';

export interface CalendarEventItem {
  id: string;
  ruleId?: string | null;
  ruleName?: string | null;
  accountId: string;
  accountName: string;
  title: string;
  eventType: CalendarEventType;
  source: 'Renewal' | 'Account' | 'ConsultancyProject' | 'ConsultancyTask' | 'Preplanned' | 'Manual';
  scheduledDate: string;
  occurrenceIndex: number;
  status: string;
  isDateOverridden: boolean;
  canReschedule: boolean;
  cascadeSupported: boolean;
  linkUrl?: string | null;
  notes: string;
  ownerName?: string | null;
  expired?: boolean | null;
  noticeServed?: boolean | null;
  licenseCount?: number | null;
  billingSchedule?: string | null;
  workType?: string | null;
}

export interface CreateCalendarEventPayload {
  accountId: string;
  title: string;
  eventType: CalendarRuleEventType;
  scheduledDate: string;
  status?: CalendarEventStatus;
  notes?: string;
}

export interface UpdateCalendarEventPayload {
  title?: string;
  scheduledDate?: string;
  status?: CalendarEventStatus;
  notes?: string;
  cascadeFuture: boolean;
}

export interface RescheduleCalendarEventResult {
  updatedEvent: CalendarEventItem;
  cascadedCount: number;
  deltaDays: number;
}

export interface CalendarScheduleRule {
  id: string;
  name: string;
  eventType: CalendarRuleEventType;
  cadenceType: CalendarCadenceType;
  customIntervalDays?: number | null;
  anchorSource: CalendarAnchorSource;
  offsetDays: number;
  horizonMonths: number;
  description: string;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface UpsertCalendarRulePayload {
  name: string;
  eventType: CalendarRuleEventType;
  cadenceType: CalendarCadenceType;
  customIntervalDays?: number | null;
  anchorSource: CalendarAnchorSource;
  offsetDays: number;
  horizonMonths: number;
  description: string;
  isActive: boolean;
  autoGenerate: boolean;
}

export interface CalendarRuleAccountSetting {
  accountId: string;
  accountName: string;
  customerType: string;
  isOmitted: boolean;
  customAnchorDate?: string | null;
  staggerOffsetDays: number;
  sourceAnchorDate?: string | null;
  sourceAnchorKind?: string | null;
  nextScheduledDate?: string | null;
  missingAnchor: boolean;
  plannedCount: number;
}

export interface UpdateRuleAccountSettingPayload {
  isOmitted: boolean;
  customAnchorDate?: string | null;
  staggerOffsetDays: number;
  regenerate: boolean;
}

export interface CalendarRuleWithAccounts {
  rule: CalendarScheduleRule;
  accounts: CalendarRuleAccountSetting[];
}

export interface CalendarSyncResult {
  ruleId: string;
  generatedCount: number;
  activeAccountsCount: number;
  omittedAccountsCount: number;
  missingAnchorCount: number;
}

// ORBIT's technical health and engagement for one account (GET /api/accounts/{id}/orbit).
// Copied from what ORBIT saved: SAMSync never scores anything itself.
// KEEP IN STEP with OrbitIndicators in backend/SamSyncOrbit.SharedData/OrbitIndicatorReader.cs
export type OrbitBand = 'green' | 'amber' | 'red' | 'unknown';

export interface OrbitTechnicalHealth {
  score: number | null;
  band: OrbitBand;
  checkedAt: string | null;
  trend: number | null;
  capped: boolean;
  target: number | null;
  reportingPct: number | null;
  topFix: string | null;
  ownTarget: number | null;
}

export interface OrbitEngagement {
  score: number | null;
  band: OrbitBand;
  checkedAt: string | null;
}

export interface OrbitIndicators {
  status: 'ok' | 'not-in-orbit' | 'unavailable';
  technicalHealth: OrbitTechnicalHealth | null;
  engagement: OrbitEngagement | null;
  /** ORBIT's saved daily scores, oldest first. */
  history?: { date: string; score: number }[];
}

// The customer's latest Snow Atlas reading, figures only (nothing scored in SAMSync)
// KEEP IN STEP with SnowAtlasSummary in backend/SamSync.Api/Data/SnowAtlasReader.cs
export interface SnowAtlasExtender {
  name: string;
  status: string | null;
  release: string | null;
  lastHeartbeat: string | null;
  disabled: boolean;
}

export interface SnowAtlasConnector {
  name: string;
  type: string | null;
  kind: string | null;
  settings: string | null;
  sync: string | null;
  lastSync: string | null;
  message: string | null;
}

export interface SnowAtlasReading {
  checkedAt: string;
  total: number | null;
  reporting: number | null;
  reportingDays: number | null;
  reportingPct: number | null;
  targetPct: number | null;
  old90: number | null;
  newestScan: string | null;
  agentsChecked: number | null;
  agents: { version: string; devices: number }[];
  agentsNote?: string | null;
  extenders: SnowAtlasExtender[];
  latestExtender: string | null;
  connectors: SnowAtlasConnector[];
  problems: string[];
}

export interface SnowAtlasSummary {
  status: 'ok' | 'no-connection' | 'no-reading' | 'unavailable';
  connection: { name: string; enabled: boolean; lastTestedAt: string | null; lastTestStatus: string | null } | null;
  reading: SnowAtlasReading | null;
}

// KEEP IN STEP with VendorReleasesController in backend/SamSync.Api/Controllers/VendorReleasesController.cs
export interface LatestProductRelease {
  vendor: string;
  productSlug: string;
  productName: string;
  version: string;
  releaseDate: string;
  pageUrl: string;
  pageTitle: string;
  checkedAt: string;
  /** Every version found for this product across its synced pages, newest first. */
  versions?: { version: string; releaseDate: string }[];
}

export interface LatestReleases {
  status: 'ok' | 'unavailable';
  products: LatestProductRelease[];
  pages: number;
  pagesWithoutVersions: { title: string; url: string }[];
}

export interface ProductReleaseDetail {
  vendor: string;
  productSlug: string;
  productName: string;
  /** Newest first, each with the notes found under it on its release notes page. */
  versions: { version: string; releaseDate: string; notes: string; pageUrl: string; pageTitle: string; checkedAt: string }[];
}

export interface CapturedReleasePage {
  url: string;
  title: string;
  productName: string;
  productSlug: string;
  releases: { version: string; releaseDate: string }[];
  saved: boolean;
}

/** Issue #172: one warning sign on an account, from SAMSync's own data (GET /api/accounts/health). It never changes the score. */
export interface HealthSignal {
  key: string;
  label: string;
  fired: boolean;
  value: string;
}

export type HealthRag = 'Green' | 'Amber' | 'Red';

/** The score, its colour and when it was read are ORBIT's, as ORBIT saved them, and null until ORBIT has scored the customer. */
export interface AccountHealth {
  accountId: string;
  score: number | null;
  rag: HealthRag | null;
  checkedAt: string | null;
  signals: HealthSignal[];
}
