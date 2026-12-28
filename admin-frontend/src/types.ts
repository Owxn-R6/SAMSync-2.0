export type RoleName = 'Admin' | 'Lead' | 'Consultant' | 'Support' | 'CJT' | 'ReadOnly';

export interface AuthMeResponse {
  id: string;
  fullName: string;
  email: string;
  role: RoleName;
  isAdmin: boolean;
  /** Issue #12: the API refuses everything but change-password and sign-out until this is false. */
  mustChangePassword?: boolean;
  mode: 'postgres' | 'demo';
}

export interface HealthResponse {
  status: string;
  service: string;
  mode: 'postgres' | 'demo';
  databaseConnected: boolean | null;
  autoEngineConfigured: boolean;
  notifyEngineConfigured: boolean;
  samsyncSiteUrl: string | null;
  orbitSiteUrl: string | null;
  timestamp: string;
}

export interface AdminUser {
  id: string;
  fullName: string;
  email: string;
  role: RoleName;
  teamName: string;
  subRole: string;
  specialties: string;
  serviceNowId: string;
  isActive: boolean;
  /** Issue #486: whether Sync offers them when work is assigned. */
  canBeAssigned: boolean;
  mustChangePassword: boolean;
  lastLoginAt: string | null;
  lockedUntil: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface AccessRequest {
  id: string;
  fullName: string;
  email: string;
  teamName: string | null;
  requestedRole: RoleName;
  justification: string | null;
  status: 'Pending' | 'Approved' | 'Declined';
  reviewedAt: string | null;
  reviewNote: string | null;
  createdAt: string;
}

export interface ImpersonationLogEntry {
  id: string;
  action: string;
  impersonationSessionId: string;
  adminUserId: string;
  adminFullName: string;
  adminEmail: string;
  targetUserId: string;
  targetFullName: string;
  targetEmail: string;
  targetRole: RoleName;
  reason: string | null;
  stopReason: string | null;
  occurredAt: string;
}

export interface ApiResourceDescriptor {
  key: string;
  label: string;
  description: string;
  app: 'samsync' | 'orbit' | 'platform';
  supportsWrite: boolean;
  supportsDelete: boolean;
  /** Set for an on/off grant of this one scope, such as accounts:retire. */
  grantScope?: string | null;
}

export interface ApiClientSummary {
  id: string;
  name: string;
  description: string;
  clientId: string;
  secretPrefix: string;
  permissions: Record<string, string>;
  scopes: string[];
  isActive: boolean;
  expiresAt: string | null;
  lastUsedAt: string | null;
  lastUsedIp: string | null;
  createdByEmail: string;
  createdAt: string;
  updatedAt: string;
}

export interface AutomationRule {
  id: string;
  name: string;
  description: string | null;
  targetApp: string;
  jobKey: string;
  triggerType: string;
  scheduleIntervalMinutes: number;
  scheduleCron?: string | null;
  triggerEventType: string | null;
  conditionsJson: string;
  actionsJson: string;
  isEnabled: boolean;
  isBuiltIn: boolean;
  /** Runs allowed in any hour; a manual Run now is not limited */
  maxRunsPerHour?: number;
  lastRunAt: string | null;
  lastRunStatus: string | null;
  createdByEmail: string | null;
}

export interface AutomationJobRun {
  id: string;
  jobName: string;
  targetApp: string;
  triggerSource: string;
  status: string;
  startedAt: string;
  finishedAt: string | null;
  summaryJson: string;
}

export interface SyncWatermark {
  id: string;
  integrationName: string;
  runId: string | null;
  status: string;
  lastAttemptAt: string | null;
  lastSuccessfulSyncAt: string | null;
  retrievedRecordCount: number;
  upsertedRecordCount: number;
  errorDetails: string | null;
}

export interface BuiltInRouteMeta {
  routePath: string;
  defaultTitle: string;
  defaultDescription: string;
}

export interface PageOverrideItem {
  appKey: 'samsync' | 'orbit';
  routePath: string;
  title: string;
  description: string;
  customHtml: string;
  layoutJson?: string | null;
  updatedBy: string;
  updatedAt: string;
}

export interface CustomPageItem {
  appKey: 'samsync' | 'orbit';
  slug: string;
  title: string;
  description: string;
  htmlContent: string;
  layoutJson?: string | null;
  updatedBy: string;
  updatedAt: string;
}

export interface PlatformConnection {
  id: string;
  accountId: string | null;
  accountName: string | null;
  platformType: string;
  displayName: string;
  baseUrl: string;
  tenantOrSiteKey: string;
  authMode: string;
  keyVaultSecretRef: string;
  isSpeShared: boolean;
  isEnabled: boolean;
  rateLimitRpm: number;
  consecutiveFailures: number;
  circuitState: 'Closed' | 'Open' | 'HalfOpen' | string;
  circuitOpenedAt: string | null;
  lastError: string | null;
  hasCredentials: boolean;
  clientIdDisplay: string | null;
  secretHint: string | null;
  metadataJson: string;
  lastTestedAt: string | null;
  lastTestStatus: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface ConnectorCredentialsInput {
  clientId?: string;
  clientSecret?: string;
  apiKey?: string;
  username?: string;
  password?: string;
  bearerToken?: string;
  tokenUrl?: string;
  scope?: string;
}

export interface ConnectorTestResponse {
  connectionId: string;
  platformType: string;
  connectionName: string;
  testMode: string;
  succeeded: boolean;
  status: 'Succeeded' | 'Failed' | 'Blocked' | string;
  httpStatusCode: number | null;
  latencyMs: number;
  message: string;
  blockedBySsrf: boolean;
  rateLimited: boolean;
  circuitState: string;
  consecutiveFailures: number;
  testedAt: string;
  // Step-by-step tests (Snow Atlas) say which step failed and why
  steps?: Array<{ name: string; permission: string | null; required: boolean; state: string; text: string }> | null;
  // A sample of what the test actually read, so you can check it's the right data. Nothing from it is stored.
  preview?: ConnectorTestPreview | null;
}

export interface ConnectorTestPreview {
  figures: Array<{ label: string; value: string }>;
  tables: Array<{ title: string; columns: string[]; rows: string[][] }>;
  problems: string[];
}

export interface BulkTestResponse {
  total: number;
  succeeded: number;
  failed: number;
  blocked: number;
  testedAt: string;
  results: ConnectorTestResponse[];
}

export interface ConnectorColumnMapping {
  sourceField: string;
  targetTable: string;
  targetColumn: string;
  notes: string | null;
}

export interface ConnectorDatasetDefinition {
  platformType: string;
  datasetKey: string;
  displayName: string;
  direction: string;
  targetSchema: string;
  targetTable: string;
  availableFields: string[];
  defaultSelectedFields: string[];
  fixedColumnMappings: ConnectorColumnMapping[];
  naturalKey: string | null;
}

export interface ConnectionDataset {
  id: string;
  connectionId: string;
  datasetKey: string;
  displayName: string;
  direction: string;
  targetSchema: string;
  targetTable: string;
  pollingIntervalMinutes: number;
  isEnabled: boolean;
  selectedFields: string[];
  filterConfigJson: string;
  lastWatermark: string | null;
  lastPolledAt: string | null;
  lastPollStatus: string | null;
  lastRecordCount: number;
  lastError: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface DatasetPollResult {
  datasetId: string;
  connectionId: string;
  platformType: string;
  datasetKey: string;
  succeeded: boolean;
  status: string;
  httpStatusCode: number | null;
  polledCount: number;
  insertedCount: number;
  updatedCount: number;
  unchangedCount: number;
  canonicalProjectedCount: number;
  unmappedAccountCount: number;
  skippedEchoCount: number;
  nextWatermark: string | null;
  circuitState: string;
  blockedBySsrf: boolean;
  rateLimited: boolean;
  message: string;
  polledAt: string;
}

export interface ConnectionPollResponse {
  connectionId: string;
  connectionName: string;
  platformType: string;
  succeeded: boolean;
  status: string;
  circuitState: string;
  totalPolledRecords: number;
  insertedCount: number;
  updatedCount: number;
  unchangedCount: number;
  canonicalProjectedCount: number;
  unmappedAccountCount: number;
  skippedEchoCount: number;
  datasets: DatasetPollResult[];
  message: string;
  polledAt: string;
}

export interface ConnectorTestLog {
  id: string;
  connectionId: string | null;
  connectionName: string | null;
  platformType: string;
  testMode: 'Saved' | 'Draft' | 'ForceAll' | 'Scheduled' | string;
  status: 'Succeeded' | 'Failed' | 'Blocked' | string;
  httpStatusCode: number | null;
  latencyMs: number;
  message: string | null;
  triggeredBy: string | null;
  testedAt: string;
}

export interface OutboundSyncJob {
  id: string;
  connectionId: string;
  connectionName: string | null;
  platformType: string | null;
  sourceApp: string;
  entityTable: string;
  entityId: string;
  operation: string;
  externalId: string | null;
  idempotencyKey: string;
  payloadJson: string;
  unmapped?: string[];
  status: 'Pending' | 'Processing' | 'Succeeded' | 'Failed' | 'DeadLetter' | 'NotSent' | string;
  retryCount: number;
  maxRetries: number;
  nextAttemptAt: string;
  lastError: string | null;
  responseJson: string | null;
  createdAt: string;
  processedAt: string | null;
}

export interface OutboundProcessResponse {
  processedAt: string;
  claimedCount: number;
  succeededCount: number;
  failedCount: number;
  deadLetterCount: number;
  deferredCount: number;
}

export interface AccountOption {
  id: string;
  name: string;
  code: string | null;
}

export interface AuditLogItem {
  id: string;
  actorUserId: string | null;
  actorName: string;
  actorEmail: string;
  sourceApp: string;
  action: string;
  entitySchema: string;
  entityTable: string;
  entityId: string | null;
  diffJson: string;
  occurredAt: string;
}

// =============================================================================
// Document Studio Types
// =============================================================================

export type DocumentBlockType =
  | 'CoverPage'
  | 'AutoToc'
  | 'HeadingNarrative'
  | 'KeyValueTable'
  | 'RepeatingTable'
  | 'KpiGrid'
  | 'RecommendationsList'
  | 'SignOffBlock'
  | 'PageBreak'
  | 'Divider'
  | 'CustomHtml';

export interface VisibilityRule {
  whenFlag?: string | null;
  collectionPath?: string | null;
  minRows?: number;
  negateFlag?: boolean;
}

/**
 * Answer-based rule on a block or section (#202). No UI editor yet: authors set it in the
 * blocks JSON. KEEP IN STEP with backend/SamSyncOrbit.Documents/ShowWhenRule.cs.
 */
export interface ShowWhenRule {
  field?: string | null;
  op?: 'equals' | 'notEquals' | 'in' | 'contains' | 'isSet' | null;
  value?: string | null;
  values?: string[] | null;
  all?: ShowWhenRule[] | null;
  any?: ShowWhenRule[] | null;
}

export interface CustomFieldDefinition {
  key: string;
  label: string;
  fieldType: string;
  answer?: boolean;
  showWhen?: ShowWhenRule | null;
  defaultValue?: string | null;
  required?: boolean;
  options?: string[] | null;
}

export interface CoverMetadataPair {
  label: string;
  valueTemplate: string;
}

export interface KeyValueTableRow {
  label: string;
  valueTemplate: string;
  suggestedValueTemplate?: string | null;
  ragField?: string | null;
  commentTemplate?: string | null;
}

export interface RepeatingTableColumn {
  header: string;
  field: string;
  width?: string | null;
  ragField?: string | null;
  nestedCollectionPath?: string | null;
  nestedColumns?: RepeatingTableColumn[] | null;
  format?: string | null;
  showWhen?: ShowWhenRule | null;
  total?: boolean;
}

export interface KpiGridItem {
  label: string;
  valueTemplate: string;
  subLabelTemplate?: string | null;
  ragField?: string | null;
}

export interface DocumentBlock {
  id: string;
  type: DocumentBlockType;
  title?: string | null;
  showWhen?: ShowWhenRule | null;
  subtitle?: string | null;
  htmlContent?: string | null;
  bodyTemplate?: string | null;
  logoAssetKey?: string | null;
  backgroundAssetKey?: string | null;
  metadataPairs?: CoverMetadataPair[] | null;
  primaryHeaderLabel?: string | null;
  valueHeaderLabel?: string | null;
  suggestedHeaderLabel?: string | null;
  ragHeaderLabel?: string | null;
  commentHeaderLabel?: string | null;
  rows?: KeyValueTableRow[] | null;
  collectionPath?: string | null;
  emptyMessage?: string | null;
  columns?: RepeatingTableColumn[] | null;
  nestedCollectionPath?: string | null;
  nestedColumns?: RepeatingTableColumn[] | null;
  nestedTitleTemplate?: string | null;
  rowFooterTemplate?: string | null;
  totalField?: string | null;
  staticRows?: { cells: Record<string, string>; band?: string | null; showWhen?: ShowWhenRule | null }[] | null;
  refPrefix?: string | null;
  totalLabel?: string | null;
  items?: KpiGridItem[] | null;
  includeSeverities?: string[] | null;
  showSignatureLine?: boolean;
  consultantNameTemplate?: string | null;
  consultantDateTemplate?: string | null;
  consultantSignatureTemplate?: string | null;
  projectedDaysTemplate?: string | null;
  actualDatesTemplate?: string | null;
  commentsTemplate?: string | null;
}

export interface DocumentSectionInstance {
  id: string;
  sectionKey: string;
  moduleKey: string;
  title: string;
  legacyTag?: string | null;
  visibilityRule: VisibilityRule;
  showWhen?: ShowWhenRule | null;
  pageBreakBefore: boolean;
  includeInToc: boolean;
  level?: number;
  blocks: DocumentBlock[];
}

export interface PageSettings {
  size: string;
  orientation: string;
  marginTopMm: number;
  marginRightMm: number;
  marginBottomMm: number;
  marginLeftMm: number;
  showHeaderLogo: boolean;
  showFooter: boolean;
  showPageNumbers: boolean;
}

export interface DocumentTemplateSchema {
  pageSettings: PageSettings;
  sections: DocumentSectionInstance[];
  customFields: CustomFieldDefinition[];
}

export interface DocumentTemplateItem {
  id: string;
  templateKey: string;
  name: string;
  documentType: string;
  targetApp: 'samsync' | 'orbit' | 'shared' | string;
  description: string;
  themeId: string | null;
  version: number;
  status: 'Draft' | 'Published' | 'Archived' | string;
  isDefault: boolean;
  schemaJson: string;
  schema: DocumentTemplateSchema;
  publishedAt: string | null;
  updatedAt: string;
}

export interface DocumentSectionLibraryItem {
  id: string;
  sectionKey: string;
  moduleKey: string;
  variant: 'Shared' | 'Healthcheck' | 'BuildSheet' | 'Consultancy' | 'Orbit' | string;
  title: string;
  description: string;
  sortOrder: number;
  legacyTag: string | null;
  visibilityRuleJson: string;
  visibilityRule: VisibilityRule;
  blocksJson: string;
  blocks: DocumentBlock[];
  isSystem: boolean;
  isActive: boolean;
  updatedAt: string;
}

export interface DocumentThemeItem {
  id: string;
  slug: string;
  name: string;
  description: string;
  primaryColor: string;
  secondaryColor: string;
  accentColor: string;
  textColor: string;
  mutedColor: string;
  fontFamily: string;
  headerLogoAssetId: string | null;
  coverBackgroundAssetId: string | null;
  customCss: string;
  headerHtml: string;
  footerHtml: string;
  isDefault: boolean;
  isActive: boolean;
  updatedAt: string;
}

export interface DocumentAssetItem {
  id: string;
  assetKey: string;
  name: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  widthPx: number | null;
  heightPx: number | null;
  createdAt: string;
  rawUrl: string;
}

export interface DocumentVariableDefinition {
  key: string;
  category: string;
  description: string;
  legacyAliases: string[];
  exampleValue: string;
}

export interface DocumentFlagDefinition {
  key: string;
  legacyTag: string;
  moduleName: string;
  description: string;
}

export interface DocumentCollectionDefinition {
  key: string;
  legacyAliases: string[];
  description: string;
  fields: string[];
}

export interface DocumentVariableCatalog {
  variables: DocumentVariableDefinition[];
  flags: DocumentFlagDefinition[];
  collections: DocumentCollectionDefinition[];
  allLegacyFieldTags: string[];
  allLegacySectionTags: string[];
}

export interface DocumentTocEntry {
  index: number;
  id: string;
  title: string;
  moduleKey: string;
}

export interface DocumentPreviewResponse {
  templateId: string;
  templateName: string;
  combinedPreviewHtml: string;
  indexHtml: string;
  tocEntries: DocumentTocEntry[];
}

export interface DocumentSnapshotHistoryItem {
  id: string;
  sourceApp: string;
  documentId: string | null;
  accountId: string | null;
  accountName: string | null;
  templateId: string | null;
  templateName: string | null;
  templateVersion: number;
  versionNumber: number;
  title: string;
  status: string;
  isFrozen: boolean;
  pdfBlobUri: string | null;
  pdfSizeBytes: number | null;
  generatedFileId: string | null;
  createdAt: string;
  createdByEmail: string | null;
}

export interface GeneratedFileHistoryItem {
  id: string;
  sourceApp: string;
  accountId: string | null;
  accountName: string | null;
  artifactType: string;
  status: string;
  progressPct: number;
  blobUri: string | null;
  requestedAt: string;
  completedAt: string | null;
}

export interface DocumentHistoryResponse {
  snapshots: DocumentSnapshotHistoryItem[];
  generatedFiles: GeneratedFileHistoryItem[];
}
