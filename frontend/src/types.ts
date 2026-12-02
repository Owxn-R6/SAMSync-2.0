export type RoleName = 'Admin' | 'Consultant' | 'Support' | 'CJT' | 'ReadOnly';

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
  samSupportOwner: string;
  intelligenceAnalyst: string;
  itxmSpecialist: string;
  accountManager: string;
  billingSchedule: string;
  vendors: string;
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
}

export interface ConsultancyProject {
  id: string;
  projectName: string;
  accountId: string;
  accountName: string;
  consultant: string;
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
  includeSignOff: boolean;
  includePlatformOverview: boolean;
  includeServerSpecs: boolean;
  includeAgents: boolean;
  includeConnectors: boolean;
  includeAdDiscovery: boolean;
  includeQuarantine: boolean;
  includeCompliance: boolean;
  includeCustomFields: boolean;
  includeCloudMetering: boolean;
  includeRecommendations: boolean;
  includeOracleSettings: boolean;
}

export interface SamDocument {
  id: string;
  documentName: string;
  accountId: string;
  accountName: string;
  projectName: string;
  consultant: string;
  documentDate: string;
  status: 'Draft' | 'Final';
  format:
    | 'Classic Snow BuildSheet'
    | 'Classic Snow Healthcheck'
    | 'Atlas Buildsheet'
    | 'Atlas Healthcheck'
    | 'Standard Consultancy';
  daysInBusinessHours: number;
  daysOutOfHours: number;
  totalConsultancyDays: number;
  portalUrl: string;
  portalAuthMethod: 'SSO' | 'User Accounts';
  inventoriedDevices: number;
  compliantApplications: number;
  sections: DocumentSections;
}

export interface MasterServer {
  id: string;
  serverName: string;
  accountName: string;
  owner: 'Softcat Owned' | 'Customer Owned';
  purpose: 'SLM' | 'Snow Inventory Server' | 'Snow DB' | 'Snow Gateway' | 'SIM';
  applicationVersion: string;
  operatingSystem: string;
  cpuSpec: string;
  ramGb: number;
  backupMethod: 'Druva' | 'Local' | 'No Backups';
  hardwareSpecStatus: HealthStatus;
  applicationVersionStatus: HealthStatus;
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

export interface BugReport {
  id: string;
  title: string;
  description: string;
  repeatable: boolean;
  severity: 'Low' | 'Medium' | 'High';
  createdBy: string;
  createdOn: string;
}

export interface FeatureRequest {
  id: string;
  title: string;
  description: string;
  priority: 'Low' | 'Medium' | 'High';
  requestedBy: string;
  createdOn: string;
}

export interface SupportCase {
  id: string;
  caseNumber: string;
  serviceNowId: string;
  accountName: string;
  contactName: string;
  assignedUser: string;
  isActive: boolean;
  priority: 'P1' | 'P2' | 'P3' | 'P4';
  state: 'Open' | 'Awaiting Customer' | 'Resolved' | 'Closed';
  shortDescription: string;
  openedAt: string;
}

export interface ServiceNowAccountMapping {
  id: string;
  serviceNowAccountName: string;
  serviceNowId: string;
  mappedAccountId?: string;
  mappedAccountName?: string;
  status: 'Pending' | 'Mapped' | 'Ignored';
  firstSeen: string;
  lastSeen: string;
}

export interface AppUser {
  id: string;
  fullName: string;
  email: string;
  role: RoleName;
  serviceNowId?: string;
  isActive: boolean;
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

export interface NoteAttachment {
  id: string;
  fileName: string;
  fileSizeBytes: number;
  contentType: string;
  dataUrl: string;
}

export interface TimelineNote {
  id: string;
  entityType: 'Account' | 'Project';
  entityId: string;
  authorName: string;
  authorRole: RoleName;
  body: string;
  createdAt: string;
  attachments: NoteAttachment[];
}
