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
  lastTestedAt: string | null;
  lastTestStatus: string | null;
  createdAt: string;
  updatedAt: string;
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
