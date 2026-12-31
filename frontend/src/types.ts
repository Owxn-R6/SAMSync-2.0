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

export type HealthStatus = 'Green' | 'Amber' | 'Red';

export interface AccountPlatform {
  platform: string;
  /** "" for none. */
  location: string;
  isMain: boolean;
}

export interface Account {
  id: string;
  name: string;
  customerType: 'Platform' | 'Intelligence' | 'Consultancy only';
  platform: string;
  platformLocation: string;
  /** Every platform, the main one first; platform and platformLocation are the main one. */
  platforms?: AccountPlatform[];
  isManagedService: boolean;
  managedServiceType?: string;
  /** Issue #547: the managed service's SLA policy id, empty for the escalation rule's limits. */
  slaPolicyId?: string;
  /** Issue #556: the parent account's id, empty for none. */
  parentAccountId?: string;
  renewalDate?: string;
  /** Empty (null) until someone fills it in (issue #435). */
  deviceCount: number | null;
  /** Read-only. 'SnowAtlas' when the count was filled from Snow Atlas; empty when typed by hand. */
  deviceCountSource?: string | null;
  /** Read-only. When the count was last set (ISO 8601). */
  deviceCountSetAt?: string | null;
  serviceNowId?: string;
  isHotCustomer: boolean;
  hotEscalationLevel?: string;
  /** When the current HOT spell started (ISO 8601). Empty when not HOT or not recorded. */
  hotSince?: string;
  /** Why the customer is HOT: required when making them HOT. */
  hotReason?: string;
  /** Only sent when removing HOT: how it was resolved. */
  hotResolution?: string;
  // Issue #486: each person is a user, set by id. The name is the user's, or an old typed name that matched no user.
  samSupportOwner: string;
  samSupportOwnerUserId?: string;
  intelligenceAnalyst: string;
  intelligenceAnalystUserId?: string;
  l3Escalation: string;
  l3EscalationUserId?: string;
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
  /** Read-only: the latest activity logged with this contact (yyyy-MM-dd), or ''. */
  lastSpokeTo?: string;
  /** Issue #556: the id of the contact on the same account this one reports to, empty for none. */
  reportsToContactId?: string;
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
  /** Read-only. 'SnowAtlas' for a product made from a Snow Atlas licence. */
  source?: string | null;
  /** Read-only. When the licence stopped appearing in Snow Atlas (ISO 8601). */
  endedAt?: string | null;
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
  /** Issue #178: when notice was served (UTC), or empty if not served or served before this was recorded. Read-only. */
  noticeServedAt?: string;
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
  /** The service they bought (GET /renewals/services), or empty. ORBIT records these three too. */
  serviceId?: string;
  /** When we told them it's ending: yyyy-MM-dd, or empty. */
  toldOn?: string;
  answer?: RenewalAnswer | '';
  /** The day the answer was recorded. Read-only. */
  answeredOn?: string;
  /** The last day they can decide, from their service's notice, or empty. Read-only. */
  decideBy?: string;
  /** Issue #549: what it's worth in pounds, or null when nobody has said. Only finance roles get it (consultancy:finance). */
  renewalValue?: number | null;
  /** One of the customer's own licences, read by a connector: not a contract with us. Read-only. */
  fromConnector?: boolean;
}

/** One renewal in the forecast (GET /api/renewals/forecast). KEEP IN STEP with RenewalForecastRow in RenewalForecast.cs. */
export interface RenewalForecastRow {
  renewalId: string;
  accountId: string;
  accountName: string;
  endDate: string;
  /** From the service's notice (NoticeDays, as in ORBIT), else the end date. */
  decideBy: string;
  daysToDecide: number;
  value: number | null;
  /** ORBIT's band for the customer, as ORBIT saved it. */
  band: OrbitBand;
  /** yes: renewed or staying; no: lost or leaving; band: weighted by ORBIT's band. */
  basis: 'yes' | 'no' | 'band';
  weight: number;
  weighted: number;
  atRisk: number;
}

export interface RenewalForecastSummary {
  months: number;
  count: number;
  withoutValue: number;
  value: number;
  weighted: number;
  atRisk: number;
  best: number;
  worst: number;
  rows: RenewalForecastRow[];
}

/** What a customer said when told their service is ending. KEEP IN STEP: ck_account_renewals_answer in db/118. */
export const RENEWAL_ANSWERS = ['Staying', 'Not sure', 'Leaving'] as const;
export type RenewalAnswer = (typeof RENEWAL_ANSWERS)[number];

/** One of our services. An admin sets them up in ORBIT. */
export interface ServiceOption {
  id: string;
  name: string;
}

/** Issue #136: how a renewal ended up, or Open while it's being worked. */
export const RENEWAL_OUTCOMES = ['Open', 'Renewed', 'At risk', 'Lost', 'Deferred'] as const;
export type RenewalOutcome = (typeof RENEWAL_OUTCOMES)[number];

/** A renewal whose follow-up still matters: it has a due next action and isn't settled. */
export const renewalNeedsFollowUp = (r: AccountRenewal): boolean =>
  !!r.nextActionDue && (r.outcome ?? 'Open') !== 'Renewed' && r.outcome !== 'Lost';
export interface DataQualityReport {
  total: number;
  checks: { key: string; label: string; fix: string; count: number; items: { id: string; name: string; link: string }[] }[];
}

export interface ConsultancyProject {
  id: string;
  projectName: string;
  accountId: string;
  accountName: string;
  consultant: string;
  consultantUserId?: string;
  /** Who in our Customer Journey team manages it. Empty on projects from before it was needed */
  cjtUserId?: string;
  /** Their name. Read-only */
  cjt?: string;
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
  /** The day it should finish, yyyy-MM-dd */
  dueDate?: string;
  /** What it's stuck on. Customer Journey sees it in ORBIT */
  waitingOn?: string;
  /** Issue #178: when it was completed (UTC), or empty if not completed or completed before this was recorded. Read-only. */
  completedAt?: string;
  description: string;
  /** Issue #770: the SOW drives this project's tasks. Read-only; false or missing on older projects. */
  sowRequired?: boolean;
  sowState?: 'None' | 'Created' | 'Signed';
  /** The admin template whose tasks replace the standard steps. Sent once, when the project is created */
  taskTemplateId?: string;
  /** Issue #781. Worked out by the server; read-only */
  time?: ProjectTime;
  /** Issue #782: the person has left or moved team. Read-only */
  consultantNeedsReplacing?: boolean;
  consultantReplaceReason?: '' | 'Left' | 'Moved team';
  cjtNeedsReplacing?: boolean;
  cjtReplaceReason?: '' | 'Left' | 'Moved team';
}

/** Hours on a project. `budget` is what was planned, `forecast` what it looks like taking */
export interface ProjectTime {
  budget: number;
  used: number;
  remaining: number;
  forecast: number;
  pace: number;
  state: '' | 'OnTrack' | 'AtRisk' | 'Over';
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
  assignedUserId?: string;
  sortOrder?: number;
  sowKey?: string;
  sowVersion?: number | null;
  /** A new SOW version was started since this task was last confirmed */
  outOfDate?: boolean;
  /** Why it can't be booked or completed; null when it can */
  blockedReason?: string | null;
  /** Hours worked, never waiting for the customer. Null until entered */
  actualHours?: number | null;
  /** The planned time came from a SOW that work has started on */
  planFixed?: boolean;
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
  title?: string;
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
  consultantUserId?: string;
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
  /** SOW only: what still stops it being issued. */
  issueBlockers?: string[];
  /** Shown to the author only; the rendered document never says this. */
  legalReview?: { id: string; section: string; text: string }[];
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

export interface ServerFolderStatus {
  path: string;
  fileCount: number;
  oldestFileAgeMinutes?: number | null;
  isErrorFolder: boolean;
  status: HealthStatus;
}

export interface ServerDatabaseStatus {
  reachable: boolean;
  latencyMs?: number | null;
  status: HealthStatus;
  error?: string | null;
  databases: { name: string; state: string }[];
}

export interface ServerImpactedAccount {
  id: string;
  name: string;
  isHotCustomer?: boolean;
}

/** One day of a server's check-ins: the highest CPU and memory it reported. */
export interface ServerHistoryDay {
  date: string;
  cpuPeakPercent: number;
  ramPeakGb: number;
}

export interface MasterServer {
  id: string;
  serverName: string;
  accountId: string;
  accountName: string;
  owner: 'Softcat Owned' | 'Customer Owned';
  purpose: 'SLM' | 'Snow Inventory Server' | 'Snow DB' | 'Snow Gateway' | 'SIM' | 'Snow Extender';
  hostingType?: 'Dedicated' | 'SPE';
  speEnvironment?: string | null;
  linkedAccountIds?: string[];
  impactedAccounts?: ServerImpactedAccount[];
  activeIssues?: string[];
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
  services: { serviceName: string; status: 'Running' | 'Stopped' | string }[];
  automations: {
    automationName: string;
    lastRunStatus: 'Success' | 'Warning' | 'Failed';
    lastRunTime: string;
  }[];
  lastTelemetryAt?: string | null;
  monitorRag?: HealthStatus | null;
  folders?: ServerFolderStatus[] | null;
  database?: ServerDatabaseStatus | null;
  createdAt?: string | null;
  /** Null when the server's monitor registered it. */
  createdByName?: string | null;
  lastRejectedAt?: string | null;
  lastRejectedReason?: string | null;
  /** What the monitor last said about itself. Null for monitors too old to say. */
  monitorVersion?: string | null;
  checkInSeconds?: number | null;
}

export interface EstateSpeEnvironmentSummary {
  speEnvironment: string;
  worstRag: HealthStatus;
  serverCount: number;
  customerCount: number;
  activeIssueCount: number;
  servers: string[];
  impactedAccounts: ServerImpactedAccount[];
}

export interface EstateSnowAtlasTenant {
  accountId: string;
  accountName: string;
  platformLocation: string;
  isHotCustomer: boolean;
  samSupportOwner: string;
  samSupportOwnerUserId: string;
  orbitScore?: number | null;
  orbitRag?: HealthStatus | null;
  orbitCheckedAt?: string | null;
  status: SnowAtlasSummary['status'];
  connectionName?: string | null;
  connectionEnabled?: boolean | null;
  lastTestStatus?: string | null;
  checkedAt?: string | null;
  activeDevices?: number | null;
  reportingDevices?: number | null;
  reportingPct?: number | null;
  targetPct?: number | null;
  unseen90Days?: number | null;
  newestScan?: string | null;
  extenders: SnowAtlasExtender[];
  connectorCount: number;
  failingConnectorCount: number;
  connectorAlerts: string[];
  readProblems: string[];
  needsAttention: boolean;
  attentionReasons: string[];
}

export interface EstateSnowSlmTenant {
  accountId: string;
  accountName: string;
  platform: string;
  platformLocation: string;
  isHotCustomer: boolean;
  samSupportOwner: string;
  samSupportOwnerUserId: string;
  orbitScore?: number | null;
  orbitRag?: 'Green' | 'Amber' | 'Red' | null;
  orbitCheckedAt?: string | null;
  status: SnowSlmSummary['status'];
  connectionName?: string | null;
  connectionEnabled?: boolean | null;
  lastTestStatus?: string | null;
  isSpeShared?: boolean | null;
  speEnvironment?: string | null;
  checkedAt?: string | null;
  customerId?: string | null;
  customerName?: string | null;
  activeDevices?: number | null;
  inactiveDevices?: number | null;
  quarantinedDevices?: number | null;
  reportingDevices?: number | null;
  reportingDays?: number | null;
  reportingPct?: number | null;
  targetPct?: number | null;
  unseen90Days?: number | null;
  newestScan?: string | null;
  usersCount?: number | null;
  applicationsCount?: number | null;
  licencesCount?: number | null;
  agentVersionsCount: number;
  agentsChecked?: number | null;
  agentsSampled: boolean;
  readProblems: string[];
  needsAttention: boolean;
  attentionReasons: string[];
}

export interface EstateHealthResponse {
  generatedAt: string;
  servers: MasterServer[];
  speEnvironments: EstateSpeEnvironmentSummary[];
  snowAtlasTenants: EstateSnowAtlasTenant[];
  snowSlmTenants?: EstateSnowSlmTenant[];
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
  /** Issue #484: cases linked to this one by hand (a vendor case's customer cases, or the reverse). Read-only. */
  linkedCaseIds?: string[];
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
  /** Kept for cases raised in Sync only. */
  description: string;
  /** Issue #654: the consultancy project it was raised from. Read-only. */
  consultancyProjectId?: string | null;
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
  /** Issue #439: where the case was raised (SAMSync, ORBIT, ServiceNowCustomer, ServiceNowTeam, Vendor, Unknown). Read-only. */
  raisedVia?: string;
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
  /** Issue #486: whether work can be given to them (admin console). */
  canBeAssigned?: boolean;
  /** The kinds of work their team does (the API's TeamWork map). Missing means all of them. */
  workKinds?: string[];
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
  followUpOwnerUserId?: string | null;
  followUpDone: boolean;
  /** The account's contacts it was with. */
  contactIds: string[];
  /** Issue #663: the case or project it was logged from. */
  caseId?: string | null;
  consultancyProjectId?: string | null;
  authorName: string;
  canEdit: boolean;
  /** 'orbit' for the summary ORBIT writes when it makes a document for the customer (issue #533). */
  sourceApp?: string;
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
  layoutJson?: string | null;
  updatedBy: string;
  updatedAt: string;
}

export interface CustomPage {
  slug: string;
  title: string;
  description: string;
  htmlContent: string;
  layoutJson?: string | null;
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
  mutedTypes?: string[];
  /** The types that can be listed in settings; locked ones are urgent and always on */
  types?: { key: string; label: string; locked: boolean }[];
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

export type CalendarEventType =
  | 'LicenseEnd'
  | 'Renewal'
  | 'ConsultancyTask'
  | CalendarRuleEventType;

/** What a meeting or a planning rule can be for. KEEP IN STEP: ck_calendar_event_type in db/118. */
export const RULE_EVENT_TYPES = [
  'Healthcheck',
  'QBR',
  'Call',
  'Check-in',
  'Kick-off',
  'Sign-off',
  'Session',
  'Reminder',
  'Consultancy',
  'Custom',
] as const;
export type CalendarRuleEventType = (typeof RULE_EVENT_TYPES)[number];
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
  /** UK time, HH:mm. Empty until somebody books it. */
  startTime?: string | null;
  durationMinutes?: number | null;
  attendees?: string | null;
  /** The link to join the online meeting. */
  joinUrl?: string | null;
}

export interface CreateCalendarEventPayload {
  accountId: string;
  title: string;
  eventType: CalendarRuleEventType;
  scheduledDate: string;
  status?: CalendarEventStatus;
  notes?: string;
  startTime?: string;
}

export interface UpdateCalendarEventPayload {
  title?: string;
  scheduledDate?: string;
  status?: CalendarEventStatus;
  notes?: string;
  /** Empty takes the time off. */
  startTime?: string;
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

export type OrbitCustomerJourneyStageCode = 'set' | 'new' | 'on' | 'ren';

export interface OrbitCustomerJourneyStage {
  code: OrbitCustomerJourneyStageCode;
  label: string;
}

export interface OrbitIndicators {
  status: 'ok' | 'not-in-orbit' | 'unavailable';
  technicalHealth: OrbitTechnicalHealth | null;
  engagement: OrbitEngagement | null;
  /** ORBIT's saved daily scores, oldest first. */
  history?: { date: string; score: number }[];
  /** ORBIT Customer Journey stage, or null when unavailable or retired. */
  customerJourneyStage?: OrbitCustomerJourneyStage | null;
}

// The customer's latest Snow Atlas reading, figures only (nothing scored in SAMSync)
// KEEP IN STEP with SnowAtlasSummary in backend/SamSync.Api/Data/SnowAtlasReader.cs
export interface SnowAtlasExtender {
  name: string;
  status: string | null;
  release: string | null;
  lastHeartbeat: string | null;
  disabled: boolean;
  /** RAG the connector worked out when it read Snow Atlas (TechHealth.ExtenderState). Missing on older readings. */
  state?: 'green' | 'amber' | 'red' | null;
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
  /** Issue #548: each publisher's licence position, one point a day, oldest first. Missing from older APIs. */
  licencePositions?: LicencePublisherTrend[];
}

// The customer's latest Snow License Manager (SLM 9 / SPE) reading, figures only (nothing scored in Sync)
// KEEP IN STEP with SnowSlmSummary in backend/SamSync.Api/Data/SnowSlmReader.cs
export interface SnowSlmReading {
  checkedAt: string;
  customerId: string | null;
  customerName: string | null;
  total: number | null;
  inactive: number | null;
  quarantined: number | null;
  reporting: number | null;
  reportingDays: number | null;
  reportingPct: number | null;
  targetPct: number | null;
  old90: number | null;
  newestScan: string | null;
  usersCount: number | null;
  applicationsCount: number | null;
  licencesCount: number | null;
  agentsChecked: number | null;
  agentsSampled: boolean;
  agents: { version: string; devices: number }[];
  agentsNote?: string | null;
  problems: string[];
}

export interface SnowSlmSummary {
  status: 'ok' | 'no-connection' | 'no-reading' | 'unavailable';
  connection: { name: string; enabled: boolean; lastTestedAt: string | null; lastTestStatus: string | null } | null;
  reading: SnowSlmReading | null;
}

export interface LicencePositionPoint {
  date: string;
  owned: number;
  required: number | null;
  shortfall: number | null;
}

export interface LicencePublisherTrend {
  publisher: string;
  points: LicencePositionPoint[];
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
  /** ORBIT's change since last week's score, as ORBIT saved it (#172). */
  trend?: number | null;
}
