export type RoleName = 'Admin' | 'Lead' | 'Consultant' | 'Support' | 'CJT' | 'ReadOnly';

export interface AuthMeResponse {
  id: string;
  fullName: string;
  email: string;
  role: RoleName;
  isAdmin: boolean;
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
  visualWorkflowUrl: string | null;
  timestamp: string;
}

export interface AdminUser {
  id: string;
  fullName: string;
  email: string;
  role: RoleName;
  teamName: string;
  specialties: string;
  serviceNowId: string;
  isActive: boolean;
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
  triggerEventType: string | null;
  conditionsJson: string;
  actionsJson: string;
  isEnabled: boolean;
  isBuiltIn: boolean;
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
  updatedBy: string;
  updatedAt: string;
}

export interface CustomPageItem {
  appKey: 'samsync' | 'orbit';
  slug: string;
  title: string;
  description: string;
  htmlContent: string;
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
  status: 'Pending' | 'Processing' | 'Succeeded' | 'Failed' | 'DeadLetter' | string;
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
