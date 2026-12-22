export type DocSectionId =
  | 'whatsnew'
  | 'features'
  | 'architecture'
  | 'database'
  | 'security'
  | 'connectors'
  | 'operations'
  | 'maintenance';

export interface DocSectionMeta {
  id: DocSectionId;
  title: string;
  shortTitle: string;
  subtitle: string;
  keywords: string[];
}

export interface TopologyNodeDetail {
  id: string;
  name: string;
  group: 'External Ingress' | 'Internal ACA Mesh' | 'Data & Vault' | 'External Platforms';
  ingress: string;
  port: string;
  image: string;
  identity: string;
  authBoundary: string;
  keyConfig: string[];
  healthPath?: string;
  cliCommand: string;
  summary: string;
}

export interface ContainerInventoryRow {
  service: string;
  resourceName: string;
  ingress: string;
  imageRepo: string;
  identity: string;
  devScale: string;
  enterpriseScale: string;
}

export interface DevEnterpriseRow {
  capability: string;
  devFree: string;
  enterprise: string;
  notes: string;
}

export interface DbSchemaInfo {
  schema: 'shared' | 'samsync' | 'orbit' | 'platform';
  objectCount: string;
  ownerPurpose: string;
  roleGrants: string;
  keyTables: string[];
  boundaryRule: string;
}

export interface ConnectorMappingRow {
  platformType: string;
  datasetKey: string;
  direction: 'Inbound' | 'Outbound' | 'Bidirectional' | 'LiveReadOnly';
  stagingTable: string;
  canonicalTargets: string;
  keyMapping: string;
  upsertKey: string;
}

export interface MigrationRow {
  script: string;
  scope: string;
  summary: string;
}

export interface RunbookItem {
  id: string;
  category: string;
  title: string;
  description: string;
  language: string;
  code: string;
}

export interface RepoModuleRow {
  path: string;
  stack: string;
  responsibility: string;
}

export const DOC_SECTIONS: DocSectionMeta[] = [
  {
    id: 'whatsnew',
    title: "What's New",
    shortTitle: "What's new",
    subtitle: 'Recent changes to SAMSync and the Admin console, newest first. "Pending release" means not yet merged and deployed.',
    keywords: ['whats new', 'changelog', 'release', 'pending', 'health score', 'my work', 'analytics', 'data quality', 'timeline', 'activity', 'renewal', 'review', 'version', 'sow', 'mobile', 'orbit look'],
  },
  {
    id: 'features',
    title: 'Features, Roles & Permissions',
    shortTitle: 'Features & roles',
    subtitle: 'What each page does and which roles can change it. The API enforces every permission.',
    keywords: ['features', 'roles', 'permissions', 'admin', 'lead', 'consultant', 'support', 'cjt', 'readonly', 'notes', 'consultancy', 'finance', 'revenue', 'health score', 'my work', 'case analytics', 'data quality', 'timeline', 'activity log', 'renewal workbench', 'document review', 'sow', 'mobile'],
  },
  {
    id: 'architecture',
    title: 'Platform Architecture & Live Topology',
    shortTitle: 'Architecture & Topology',
    subtitle: 'Container apps, ingress boundaries, Dev $0 vs Enterprise topology, and live health wiring.',
    keywords: [
      'architecture',
      'topology',
      'containers',
      'ca-admin',
      'samsync',
      'orbit',
      'auto-engine',
      'notify-engine',
      'n8n',
      'job-connector-poller',
      'bicep',
      'dev',
      'enterprise',
      'minReplicas',
      'scale to zero',
    ],
  },
  {
    id: 'database',
    title: 'Database Schema & Connector Table Mapping',
    shortTitle: 'Database & Mapping',
    subtitle: 'Four-schema PostgreSQL isolation rules, zero cross-schema FKs, and canonical connector targets.',
    keywords: [
      'database',
      'postgres',
      'postgresql',
      'shared',
      'samsync',
      'orbit',
      'platform',
      'foreign key',
      'connector_records',
      'connection_datasets',
      'connection_secrets',
      'outbound_sync_jobs',
      'servicenow',
      'snowatlas',
      'snowslm',
      'aternity',
      'flexera',
      'migration',
      '012',
      'ef core',
    ],
  },
  {
    id: 'security',
    title: 'Security, Auth & Secret Boundaries',
    shortTitle: 'Security & Vaults',
    subtitle: 'Signed cookies, impersonation handoffs, X-Internal-Key mesh, AES-256-GCM vs Key Vault, and SSRF defense.',
    keywords: [
      'security',
      'auth',
      'cookie',
      'impersonation',
      'internal key',
      'aes-256-gcm',
      'key vault',
      'connector_encryption_key',
      'secret',
      'ssrf',
      'imds',
      'rfc1918',
      'OutboundUrlValidator',
      'write-only',
      'audit_log',
      'gdpr',
    ],
  },
  {
    id: 'connectors',
    title: 'Connector Polling & Bidirectional Sync Flow',
    shortTitle: 'Connectors & Sync',
    subtitle: 'Scheduled 5-minute polling, on-demand Force Test, staging hashes, circuit breaker, and ServiceNow write-back.',
    keywords: [
      'connector',
      'force test',
      'test-all',
      'polling',
      'cron',
      'watermark',
      'sys_updated_on',
      'payload_sha256',
      'circuit breaker',
      'rate limit',
      'outbound',
      'skip locked',
      'loop prevention',
      'correlation_id',
      'u_samsync_sync_origin',
    ],
  },
  {
    id: 'operations',
    title: 'Container & Azure Operations Runbook',
    shortTitle: 'Azure & Container Ops',
    subtitle: 'Ready-to-run PowerShell 5.1 commands for logs, restarts, secret rotation, GHCR tags, and rollback.',
    keywords: [
      'operations',
      'runbook',
      'azure',
      'containerapp',
      'logs',
      'restart',
      'revision',
      'rollback',
      'powershell',
      'secret',
      'job',
      'cron',
      'quay',
      'ghcr',
      'rg-samsync-orbit-dev-eu',
    ],
  },
  {
    id: 'maintenance',
    title: 'Codebase Maintenance & CI/CD Guide',
    shortTitle: 'Maintenance & CI/CD',
    subtitle: 'Solution map, GitHub Actions workflows, local verification gates, adding adapters, and known pitfalls.',
    keywords: [
      'maintenance',
      'code',
      'dotnet',
      'react',
      'vite',
      'github actions',
      'workflow_dispatch',
      'main',
      'scheduled publish',
      'build',
      'test',
      'bicep',
      'adapter',
      'pitfall',
      'snake case',
    ],
  },
];

export interface ReleaseNote {
  status: 'Pending release' | 'Released';
  title: string;
  detail: string;
}

export const RELEASE_NOTES: ReleaseNote[] = [
  { status: 'Pending release', title: 'Customer health score', detail: 'The score out of 100 and its colour come from ORBIT, so both apps always show the same one. SAMSync lists its own warning signs beside it; admins set when those show on the Admin console Overview.' },
  { status: 'Pending release', title: 'My work', detail: 'Mine / Team switch on Home and "Mine" filters on Accounts, Cases, Tasks and Consultancy, remembered in saved views.' },
  { status: 'Pending release', title: 'Activity log and last touch', detail: 'Log calls, meetings, emails and QBRs on an account with follow-ups; Accounts shows Last Touch. Needs db script 039.' },
  { status: 'Pending release', title: 'Customer timeline', detail: 'One newest-first history of cases, HOT, renewals, projects, final documents, notes and logged activities on each account.' },
  { status: 'Pending release', title: 'Case analytics and data quality', detail: 'A Case analytics tab on Reports with CSV export, and a Data quality page for Admin and Lead.' },
  { status: 'Pending release', title: 'Renewal workbench and licence allocations', detail: 'Owner, next action, outcome and follow-ups on renewals; products and licence counts are saved per renewal. Needs db scripts 035 and 038.' },
  { status: 'Pending release', title: 'Document review and versions', detail: 'Submit, return, approve and sign off; issued Finals are locked and versions are major.minor. Needs db scripts 036 and 037.' },
  { status: 'Pending release', title: 'Statement of Work engine, phase 1', detail: 'Template blocks can show or hide based on answers, and print answers in text. There is no SOW screen or clause wording yet.' },
  { status: 'Pending release', title: 'Phones, tablets and ORBIT look', detail: 'SAMSync fits phone and tablet screens and borrows ORBIT number tiles, list rows and lit bars.' },
  { status: 'Pending release', title: 'Permissions', detail: 'Notes can be deleted by their author, an Admin or a Lead. Revenue and gross profit are only returned to finance roles.' },
  { status: 'Pending release', title: 'Reliability and everyday fixes', detail: 'Database retries, clearer errors, faster case loading, overdue tasks, keyboard access and labelled form fields, and CodeQL and Trivy scans in CI.' },
  { status: 'Pending release', title: 'Saving and loading', detail: 'Unsaved edits are kept, failed saves and loads are shown, cached records are cleared on sign-out, and "today" uses the local date.' },
  { status: 'Pending release', title: 'Security improvements', detail: 'Security headers, health probes, non-root site containers, rate limiting, attachment type and size checks, stricter page HTML cleaning, and first admin accounts read from configuration.' },
  { status: 'Pending release', title: 'Migration tracking', detail: 'apply-db.ps1 records which scripts have run, with -DryRun and -Baseline.' },
  { status: 'Pending release', title: 'Sign-out everywhere', detail: 'Signing out, a password change or a role change ends your sessions on every device and in all three apps. Needs db script 040.' },
  { status: 'Pending release', title: 'Stronger sign-in tokens and admin requests', detail: 'Each kind of token is signed with its own key, and Admin console changes require a request header. Reload any open console after deploying.' },
  { status: 'Pending release', title: 'Error screen and unsaved-changes warning', detail: 'A "Something went wrong" screen with Reload, a warning before closing a tab with unsaved changes, and clearer copy and attach buttons.' },
  { status: 'Pending release', title: 'Comment times and case number', detail: 'Comment times show in your local time, and a case has a button to copy its number.' },
  { status: 'Pending release', title: 'Monitoring', detail: 'Azure alerts, a warning before the daily log cap (0.5 GB in dev) and an Application Insights resource. No app telemetry is sent to it yet.' },
  { status: 'Pending release', title: 'Engines and deploy scripts', detail: 'The automation and notification engines can run as several replicas, and deploy scripts pass secrets to az through short-lived files.' },
  { status: 'Released', title: 'AI case summaries and categories', detail: 'Optional, controlled from the Admin console Overview with a daily limit.' },
  { status: 'Released', title: 'Live / demo data switch', detail: 'Demo data lives in a separate database.' },
  { status: 'Released', title: 'HOT customers, saved views, product releases', detail: 'HOT history with RAG levels, saved list filters, safer CSV export and Flexera release versions.' },
];

export const FEATURE_ROWS: { area: string; what: string; who: string }[] = [
  { area: 'Home and My work', what: 'Dashboard with Mine / Team switch, renewal follow-ups, my follow-ups and at-risk accounts. "Mine" matches your account roles, assigned cases and tasks.', who: 'Everyone. Support, Consultant and CJT start on Mine.' },
  { area: 'Customer health score', what: 'ORBIT\'s score: 75 and up is Green, 50 to 74 Amber, below 50 Red. Not scored until ORBIT has a Snow Atlas reading. Warning signs beside it: urgent or old cases, case spikes, near renewals, renewals at risk or lost, quiet contacts, no logged activity, a falling score and HOT.', who: 'Everyone reads; Admin sets when warning signs show.' },
  { area: 'Activity log', what: 'Calls, meetings, emails, QBRs, workshops and site visits with follow-ups. Drives Last Touch.', who: 'Account editors log; the author, Admin or Lead change or delete.' },
  { area: 'Timeline', what: 'Account tab listing cases, HOT, renewals, projects, final documents, notes and logged activities, with type and date filters.', who: 'Everyone.' },
  { area: 'Renewal workbench', what: 'Owner, next action and due date, outcome (Open, Renewed, At risk, Lost, Deferred) and a follow-up thread.', who: 'Renewal editors.' },
  { area: 'Case analytics', what: 'Reports tab: cases opened and closed, ageing, time to close and top customers, with CSV export.', who: 'Everyone who can read cases.' },
  { area: 'Data quality', what: 'Counts of records that need fixing, with a link to each.', who: 'Admin and Lead.' },
  { area: 'Document review and versions', what: 'The author submits; an Admin or Lead who did not write it approves or returns it. Issued Finals are locked; a new version needs a reason.', who: 'Document writers submit; Admin and Lead approve.' },
  { area: 'SOW engine (phase 1)', what: 'Show-when rules and answer placeholders in document templates. No SOW screen yet.', who: 'Template and document authors.' },
  { area: 'Mobile layout', what: 'Menus, tables and forms adapt to phone and tablet widths.', who: 'Everyone.' },
];

export const ROLE_ROWS: { action: string; roles: string }[] = [
  { action: 'Read accounts, renewals, cases, documents, tasks, consultancy', roles: 'All six roles' },
  { action: 'Edit accounts and renewals', roles: 'Admin, Lead, Consultant, Support' },
  { action: 'Retire or reinstate an account', roles: 'Admin, Lead, CJT' },
  { action: 'Delete an account; manage users', roles: 'Admin' },
  { action: 'Edit cases and ServiceNow mappings', roles: 'Admin, Lead, Support' },
  { action: 'Edit consultancy projects', roles: 'Admin, Lead, Consultant, CJT' },
  { action: 'See revenue and gross profit', roles: 'Admin, Lead, CJT (API clients need consultancy:finance)' },
  { action: 'Edit tasks', roles: 'Admin, Lead, Consultant' },
  { action: 'Create and edit documents', roles: 'Admin, Lead, Consultant' },
  { action: 'Approve documents; data quality', roles: 'Admin, Lead' },
  { action: 'Post notes', roles: 'Admin, Lead, Consultant, Support, CJT' },
  { action: 'Delete notes', roles: 'Own notes: the author. Any note: Admin, Lead' },
];

export const TOPOLOGY_NODES: Record<string, TopologyNodeDetail> = {
  'ca-admin': {
    id: 'ca-admin',
    name: 'Platform Admin Console (ca-admin-dev)',
    group: 'External Ingress',
    ingress: 'External HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-admin:sha-<short>',
    identity: 'mi-admin-api-{env}',
    authBoundary: 'AUTH_SIGNING_KEY HMAC cookie + Admin role policy; zero access for non-Admin roles',
    keyConfig: ['ConnectionStrings__Default', 'AUTO_ENGINE_URL', 'NOTIFY_ENGINE_URL', 'CONNECTOR_ENCRYPTION_KEY / KEY_VAULT_URL'],
    healthPath: '/api/health',
    cliCommand: 'az containerapp show -g rg-samsync-orbit-dev-eu -n ca-admin-dev -o table\naz containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-admin-dev --tail 60 --type console',
    summary: 'Single-container Admin.Api + React SPA serving Users, Unified API Clients, Automation/n8n, Page Studio, Connector Control Plane, Audit Log, and Documentation.',
  },
  'ca-samsync-site': {
    id: 'ca-samsync-site',
    name: 'SAMSync 2.0 Web & Proxy (ca-samsync-site-dev)',
    group: 'External Ingress',
    ingress: 'External HTTPS (:8080 -> proxy /api/*)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-site:sha-<short>',
    identity: 'Managed via Nginx reverse proxy',
    authBoundary: 'External TLS termination; proxies /api/* internally to ca-samsync-api',
    keyConfig: ['API_UPSTREAM=http://ca-samsync-api-{env}', 'Nginx SPA fallback'],
    healthPath: '/api/health',
    cliCommand: '$fqdn = az containerapp show -g rg-samsync-orbit-dev-eu -n ca-samsync-site-dev --query properties.configuration.ingress.fqdn -o tsv\nInvoke-RestMethod "https://$fqdn/api/health"',
    summary: 'Serves the SAMSync 2.0 customer workspace SPA and proxies API calls to ca-samsync-api inside the Container Apps environment.',
  },
  'ca-orbit-site': {
    id: 'ca-orbit-site',
    name: 'ORBIT Web & Proxy (ca-orbit-site-dev)',
    group: 'External Ingress',
    ingress: 'External HTTPS (:8080 -> proxy /api/*)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/orbit-site:sha-<short>',
    identity: 'Managed via Nginx reverse proxy',
    authBoundary: 'External TLS termination; proxies /api/* internally to ca-orbit-api',
    keyConfig: ['ORBIT_API_UPSTREAM', 'Nginx reverse proxy'],
    healthPath: '/api/health',
    cliCommand: '$fqdn = az containerapp show -g rg-samsync-orbit-dev-eu -n ca-orbit-site-dev --query properties.configuration.ingress.fqdn -o tsv\nInvoke-RestMethod "https://$fqdn/api/health"',
    summary: 'Serves the ORBIT executive/engagement telemetry frontend and forwards /api/* traffic to ca-orbit-api.',
  },
  'ca-n8n': {
    id: 'ca-n8n',
    name: 'n8n Visual Workflows (ca-n8n-dev)',
    group: 'External Ingress',
    ingress: 'External HTTPS (:5678)',
    port: '5678',
    image: 'ghcr.io/n8n-io/n8n:latest (flag for pin)',
    identity: 'Standalone container',
    authBoundary: 'N8N_ENCRYPTION_KEY + basic/SSO UI auth',
    keyConfig: ['N8N_ENCRYPTION_KEY', 'DB_TYPE=postgresdb (Enterprise)'],
    cliCommand: 'az containerapp show -g rg-samsync-orbit-dev-eu -n ca-n8n-dev --query "{running:properties.runningStatus,replicas:properties.template.scale}"',
    summary: 'Visual workflow engine launched from Admin Console for low-code orchestration and custom webhook flows.',
  },
  'ca-samsync-api': {
    id: 'ca-samsync-api',
    name: 'SAMSync 2.0 API (ca-samsync-api-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-api:sha-<short>',
    identity: 'mi-samsync-api-{env}',
    authBoundary: 'Shared signed cookies + API client auth; zero access to platform.connection_secrets or Key Vault connector secrets',
    keyConfig: ['ConnectionStrings__Default', 'AUTH_SIGNING_KEY', 'AUTO_ENGINE_URL', 'ADMIN_CONSOLE_URL'],
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-samsync-api-dev --tail 60 --type console',
    summary: 'Core SAMSync backend reading shared.* and samsync.* tables, serving GET /api/connector-data, and enqueueing outbound sync jobs.',
  },
  'ca-orbit-api': {
    id: 'ca-orbit-api',
    name: 'ORBIT API (ca-orbit-api-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/orbit-api:sha-<short>',
    identity: 'mi-orbit-api-{env}',
    authBoundary: 'Shared signed cookies + X-Dashboard: 1 CSRF check on writes; zero connector secret access',
    keyConfig: ['ConnectionStrings__Default', 'AUTH_SIGNING_KEY', 'AUTO_ENGINE_URL'],
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-orbit-api-dev --tail 60 --type console',
    summary: 'ORBIT read/write API overlaying live orbit.platform_checks, orbit.signals, and shared.connector_records, and enqueueing ServiceNow cases via IOutboundSyncDispatcher.',
  },
  'ca-auto-engine': {
    id: 'ca-auto-engine',
    name: 'Automation & Connector Engine (ca-auto-engine-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-automation:sha-<short>',
    identity: 'mi-auto-engine-{env}',
    authBoundary: 'X-Internal-Key constant-time check on all routes except /health; sole egress container for external connector APIs',
    keyConfig: ['INTERNAL_SERVICE_KEY', 'CONNECTOR_ENCRYPTION_KEY / KEY_VAULT_URL', 'CONNECTOR_ALLOWED_PRIVATE_HOSTS', 'NOTIFY_ENGINE_URL'],
    healthPath: '/health',
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-auto-engine-dev --tail 80 --type console',
    summary: 'Executes Force Test / Force Test All, SSRF validation, RPM-limited polling, staging-to-canonical projection, circuit breaking, and ServiceNow outbound dispatch.',
  },
  'ca-notify-engine': {
    id: 'ca-notify-engine',
    name: 'Notification Engine (ca-notify-engine-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-notifications:sha-<short>',
    identity: 'mi-notify-engine-{env}',
    authBoundary: 'X-Internal-Key protected; receives outbox alerts (including connector circuit-open alarms)',
    keyConfig: ['ConnectionStrings__Default', 'INTERNAL_SERVICE_KEY'],
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-notify-engine-dev --tail 60 --type console',
    summary: 'Dispatches platform notifications, escalation emails, and connector circuit-open / dead-letter operational alerts.',
  },
  'job-connector-poller': {
    id: 'job-connector-poller',
    name: 'Scheduled Connector Poller (job-connector-poller-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Scheduled Cron Job (*/5 * * * *)',
    port: 'N/A',
    image: 'quay.io/curl/curl:8.11.1',
    identity: 'Uses internal-service-key secret',
    authBoundary: 'No ingress; sends POST /api/connectors/poll-due and /outbound/process with X-Internal-Key',
    keyConfig: ['AUTO_ENGINE_URL', 'INTERNAL_SERVICE_KEY', 'Cron: */5 * * * *'],
    cliCommand: 'az containerapp job start -g rg-samsync-orbit-dev-eu -n job-connector-poller-dev\naz containerapp job execution list -g rg-samsync-orbit-dev-eu -n job-connector-poller-dev -o table',
    summary: 'ACA Consumption scheduled job keeping Dev at $0 (minReplicas = 0) by waking ca-auto-engine every 5 minutes to run due dataset polls and outbound queues.',
  },
  postgres: {
    id: 'postgres',
    name: 'Shared PostgreSQL 16 (samsync_orbit_{env})',
    group: 'Data & Vault',
    ingress: 'SSL/TLS (:5432)',
    port: '5432',
    image: 'Azure Database for PostgreSQL Flexible Server',
    identity: 'Least-privilege roles (role_admin_api, role_auto_engine, role_samsync_api, role_orbit_api, role_bi_ro)',
    authBoundary: 'Four isolated schemas: shared, samsync, orbit, platform. Zero cross-schema FKs between samsync and orbit.',
    keyConfig: ['Schema built by db/001..db/041 (014 is run by hand)', 'platform.connection_secrets restricted strictly to role_admin_api & role_auto_engine'],
    cliCommand: 'az postgres flexible-server show -g rg-samsync-orbit-dev-eu --name samsyncorbit-pg-dev-oym2b2 --query "{fqdn:fullyQualifiedDomainName,state:state}"',
    summary: 'Single shared relational backbone uniting SAMSync 2.0, ORBIT telemetry, Connector staging records, and the platform control plane.',
  },
  'secret-vault': {
    id: 'secret-vault',
    name: 'IConnectorSecretStore Vault',
    group: 'Data & Vault',
    ingress: 'Dev: platform.connection_secrets | Ent: Azure Key Vault',
    port: '443 / 5432',
    image: 'Pluggable provider in SamSyncOrbit.Connectors',
    identity: 'Dev: CONNECTOR_ENCRYPTION_KEY (32B AES-256-GCM) | Ent: Key Vault RBAC',
    authBoundary: 'Admin.Api writes only; AutoEngine reads only; SamSync.Api, Orbit.Api, BI & UI never see plaintext secrets.',
    keyConfig: ['Per-row random 12-byte nonce + 16-byte auth tag', 'AAD bound to connection_id UUID'],
    cliCommand: 'az containerapp secret list -g rg-samsync-orbit-dev-eu -n ca-admin-dev --query "[].name" -o table',
    summary: 'Zero-plaintext credential vault supporting $0 Dev encrypted PostgreSQL storage and Managed Identity Azure Key Vault in Enterprise.',
  },
  'external-apis': {
    id: 'external-apis',
    name: 'External Platform APIs',
    group: 'External Platforms',
    ingress: 'Outbound HTTPS only via OutboundUrlValidator',
    port: '443',
    image: 'ServiceNow, Snow Atlas, Snow SLM, Aternity, FlexeraOne, CustomRest',
    identity: 'OAuth2 Client Credentials / API Key / Bearer per connection',
    authBoundary: 'Pre-connect DNS pinning blocks loopback, 169.254.169.254 IMDS, link-local, and non-allowlisted RFC1918 targets.',
    keyConfig: ['Sliding-window rate_limit_rpm', 'Circuit opens after 5 consecutive failures'],
    cliCommand: '# Trigger live validation via Admin Console -> Connections -> Force Test / Force Test All',
    summary: 'Customer-facing and third-party SaaS/on-prem data sources polled on schedule and updated via ServiceNow outbound sync.',
  },
};

export const CONTAINER_INVENTORY: ContainerInventoryRow[] = [
  {
    service: 'Admin Console (UI + API)',
    resourceName: 'ca-admin-{env}',
    ingress: 'External :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-admin',
    identity: 'mi-admin-api-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 3',
  },
  {
    service: 'SAMSync Web Proxy',
    resourceName: 'ca-samsync-site-{env}',
    ingress: 'External :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-site',
    identity: 'None',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 4',
  },
  {
    service: 'SAMSync Backend API',
    resourceName: 'ca-samsync-api-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-api',
    identity: 'mi-samsync-api-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 4',
  },
  {
    service: 'ORBIT Web Proxy',
    resourceName: 'ca-orbit-site-{env}',
    ingress: 'External :8080',
    imageRepo: 'ghcr.io/owxn-r6/orbit-site',
    identity: 'None',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 4',
  },
  {
    service: 'ORBIT Backend API',
    resourceName: 'ca-orbit-api-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/orbit-api',
    identity: 'mi-orbit-api-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 4',
  },
  {
    service: 'Automation & Connectors',
    resourceName: 'ca-auto-engine-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-automation',
    identity: 'mi-auto-engine-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 2',
  },
  {
    service: 'Notification Engine',
    resourceName: 'ca-notify-engine-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-notifications',
    identity: 'mi-notify-engine-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 2',
  },
  {
    service: 'Visual Workflow (n8n)',
    resourceName: 'ca-n8n-{env}',
    ingress: 'External :5678',
    imageRepo: 'ghcr.io/n8n-io/n8n',
    identity: 'None',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 1',
  },
  {
    service: 'Connector Poller Cron Job',
    resourceName: 'job-connector-poller-{env}',
    ingress: 'None (Cron */5 * * * *)',
    imageRepo: 'quay.io/curl/curl:8.11.1',
    identity: 'X-Internal-Key secret',
    devScale: 'Scheduled $0 job',
    enterpriseScale: 'Scheduled + in-proc worker',
  },
  {
    service: 'PDF Renderer (Gotenberg)',
    resourceName: 'ca-pdf-renderer-{env}',
    ingress: 'Internal :3000',
    imageRepo: 'docker.io/gotenberg/gotenberg:8.15.2',
    identity: 'None (internal only)',
    devScale: 'min 0 / max 2',
    enterpriseScale: 'min 1 / max 2',
  },
  {
    service: 'Flexera Community Cases Job',
    resourceName: 'job-flexera-cases-{env}',
    ingress: 'None (Cron */30 * * * *)',
    imageRepo: 'ghcr.io/owxn-r6/samsync-flexera-cases',
    identity: 'X-Internal-Key + Flexera sign-in secrets',
    devScale: 'Scheduled job',
    enterpriseScale: 'Scheduled job',
  },
  {
    service: 'Flexera Release Notes Job',
    resourceName: 'job-flexera-release-notes-{env}',
    ingress: 'None (Cron 30 5 * * *)',
    imageRepo: 'ghcr.io/owxn-r6/samsync-flexera-cases',
    identity: 'X-Internal-Key',
    devScale: 'Scheduled job, once a day',
    enterpriseScale: 'Scheduled job',
  },
  {
    service: 'Azure OpenAI (AI case summaries)',
    resourceName: 'oai-samsyncorbit-{env}-<suffix>',
    ingress: 'Azure endpoint, keys disabled (Entra ID only)',
    imageRepo: 'Deployment gpt-4o (2024-11-20), Standard',
    identity: 'mi-auto-engine-{env} (Cognitive Services OpenAI User)',
    devScale: 'Sweden Central, capacity 10; created by infra/add-ai-summaries-dev.ps1',
    enterpriseScale: 'Planned: UK region, needs production sign-off',
  },
];

export const DEV_VS_ENTERPRISE: DevEnterpriseRow[] = [
  {
    capability: 'Connector Credential Vault',
    devFree: 'EncryptedPostgresConnectorSecretStore (AES-256-GCM + CONNECTOR_ENCRYPTION_KEY)',
    enterprise: 'KeyVaultConnectorSecretStore (Azure Key Vault + Managed Identity RBAC)',
    notes: 'Controlled automatically via KEY_VAULT_URL presence.',
  },
  {
    capability: 'Scheduled Polling with minReplicas=0',
    devFree: 'job-connector-poller-dev wakes ca-auto-engine-dev every 5 minutes',
    enterprise: 'In-process BackgroundService + Scheduled Job backup (minReplicas >= 1)',
    notes: 'Keeps Dev Consumption cost at $0 when idle.',
  },
  {
    capability: 'Live / demo data',
    devFree: 'Admin Overview switch (shared.app_settings data_mode) between samsync_orbit_dev and samsync_orbit_demo',
    enterprise: 'Planned: live only; the demo database is a development aid',
    notes: 'db scripts must be applied to both databases (apply-db.ps1 -Demo).',
  },
  {
    capability: 'AI case summaries & categories',
    devFree: 'Open ServiceNow cases of mapped customers; mode off / manual / automatic and a daily limit on Admin Overview; GBP 10 budget alert',
    enterprise: 'Not enabled: needs privacy, security and cost sign-off (issue #141)',
    notes: 'Case notes are read from ServiceNow only when summarising and are never stored or logged; only the latest summary is kept.',
  },
  {
    capability: 'Azure Resource Group & Region',
    devFree: 'rg-samsync-orbit-dev-eu (North Europe)',
    enterprise: 'Dedicated prod/ent RG + VNet integration',
    notes: 'Private endpoints toggle via enablePrivateEndpoints.',
  },
  {
    capability: 'Network & IP Allowlisting',
    devFree: 'Public ingress enabled for browser testing',
    enterprise: 'CIDR IP restrictions via allowedClientIp / adminAllowedClientIp + Private Endpoints',
    notes: 'RFC1918 connector hosts allowlisted via CONNECTOR_ALLOWED_PRIVATE_HOSTS.',
  },
];

export const DB_SCHEMAS: DbSchemaInfo[] = [
  {
    schema: 'shared',
    objectCount: '30 tables and views',
    ownerPurpose: 'Canonical cross-application master data shared cleanly between SAMSync 2.0, ORBIT, and Admin Console.',
    roleGrants: 'role_admin_api (RW config/users/connections), role_samsync_api & role_orbit_api (app writes + RO staging), role_auto_engine (upsert canonical)',
    keyTables: [
      'shared.users',
      'shared.accounts',
      'shared.account_identifiers',
      'shared.contacts',
      'shared.cases',
      'shared.document_snapshots',
      'shared.renewal_products',
      'shared.platform_connections',
      'shared.connection_datasets',
      'shared.connector_records',
      'shared.api_clients',
      'shared.audit_log',
      'shared.page_overrides',
      'shared.custom_pages',
    ],
    boundaryRule: 'References only shared.*; acts as the single correlation bridge between samsync.* and orbit.*.',
  },
  {
    schema: 'samsync',
    objectCount: '20 tables',
    ownerPurpose: 'SAMSync 2.0 customer consultancy delivery, calendar scheduling, healthcheck workbooks, tasks, the customer activity log and servers.',
    roleGrants: 'role_samsync_api (RW), role_auto_engine (master_servers upsert), role_admin_api (governance)',
    keyTables: [
      'samsync.master_servers',
      'samsync.account_profiles',
      'samsync.account_activities',
      'samsync.documents',
      'samsync.calendar_events',
      'samsync.tasks',
      'samsync.consultancy_engagements',
    ],
    boundaryRule: 'Zero foreign keys pointing to orbit.*; joins only through shared.accounts or shared.users.',
  },
  {
    schema: 'orbit',
    objectCount: '11 tables',
    ownerPurpose: 'ORBIT executive engagement telemetry, platform checks, signals, daily device metrics, QBR plans, and read snapshots.',
    roleGrants: 'role_orbit_api (RW engagement/settings/snapshots), role_auto_engine (checks/signals/metrics upsert)',
    keyTables: [
      'orbit.platform_checks',
      'orbit.signals',
      'orbit.account_metrics_daily',
      'orbit.account_settings',
      'orbit.engagement_snapshots',
      'orbit.read_snapshots',
    ],
    boundaryRule: 'Zero foreign keys pointing to samsync.*; never persists live Microsoft Graph mail or Teams payloads.',
  },
  {
    schema: 'platform',
    objectCount: '9 tables',
    ownerPurpose: 'Infrastructure control-plane internals: encrypted connector secrets, test history, outbound sync queue, automation jobs, outbox.',
    roleGrants: 'platform.connection_secrets strictly restricted to role_admin_api + role_auto_engine (REVOKED from all other roles & PUBLIC)',
    keyTables: [
      'platform.connection_secrets',
      'platform.connector_test_logs',
      'platform.outbound_sync_jobs',
      'platform.sync_watermarks',
      'platform.automation_rules',
      'platform.automation_job_runs',
      'platform.outbox_events',
    ],
    boundaryRule: 'SamSync.Api and Orbit.Api may enqueue to platform.outbound_sync_jobs only; zero SELECT on platform.connection_secrets.',
  },
];

export const CONNECTOR_TABLE_MAPPINGS: ConnectorMappingRow[] = [
  {
    platformType: 'ServiceNow',
    datasetKey: 'accounts',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.accounts, shared.account_identifiers',
    keyMapping: 'sys_id -> servicenow_account_id; number -> servicenow_acct_number; name -> accounts.name; u_account_manager -> account_manager',
    upsertKey: '(identifier_type, identifier_value)',
  },
  {
    platformType: 'ServiceNow',
    datasetKey: 'contacts',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.contacts',
    keyMapping: 'sys_id -> servicenow_contact_id; name -> full_name; email -> email; title -> job_role; account -> resolved account_id',
    upsertKey: 'servicenow_contact_id (scoped to account_id)',
  },
  {
    platformType: 'ServiceNow',
    datasetKey: 'cases',
    direction: 'Bidirectional',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.cases (outbound via platform.outbound_sync_jobs)',
    keyMapping: 'sys_id -> servicenow_case_id; number -> case_number; priority -> priority; state -> state; active -> is_active; short_description; description; close_notes',
    upsertKey: 'servicenow_case_id / case_number',
  },
  {
    platformType: 'SnowAtlas',
    datasetKey: 'technical_health',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.account_identifiers, orbit.platform_checks',
    keyMapping: 'tenant -> snow_atlas_tenant_id; whole reading (computers, Extenders, connectors, agent versions) -> detail_json; raw counts -> summary_json; old90 -> stale_device_count; status Unknown. Not scored here: ORBIT works out the health score from it',
    upsertKey: '(account_id, checked_at, SnowAtlas)',
  },
  {
    platformType: 'SnowSLM',
    datasetKey: 'customers',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.account_identifiers, samsync.master_servers',
    keyMapping: 'customerId -> snow_slm_customer_id; customerName -> snow_slm_customer_name; serverName / appVersion -> samsync.master_servers',
    upsertKey: '(identifier_type, identifier_value) / server_name',
  },
  {
    platformType: 'SnowSLM',
    datasetKey: 'health_metrics',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'orbit.platform_checks, orbit.account_metrics_daily, orbit.signals',
    keyMapping: 'totalDevices -> total_device_count; activeDevices -> active_device_count; staleDevices -> stale_device_count; dujStatus -> detail_json',
    upsertKey: '(account_id, metric_date, SnowSLM)',
  },
  {
    platformType: 'Aternity',
    datasetKey: 'device_health',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'orbit.platform_checks, orbit.account_metrics_daily, orbit.signals',
    keyMapping: 'totalDevices -> total_device_count; activeDevices -> active_device_count; signals -> orbit.signals',
    upsertKey: '(account_id, metric_date, Aternity)',
  },
  {
    platformType: 'FlexeraOne',
    datasetKey: 'inventory_summary',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.account_identifiers, orbit.account_metrics_daily',
    keyMapping: 'orgId -> flexera_customer_id; deviceCount -> total_device_count; activeCount -> active_device_count; summary -> breakdown_json',
    upsertKey: '(account_id, metric_date, FlexeraOne)',
  },
  {
    platformType: 'FlexeraDocs',
    datasetKey: 'release_notes',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.vendor_release_notes',
    keyMapping: 'Sent in once a day by the release notes job (headless browser, no sign-in; the poller skips it because the site refuses plain HTTP): one row per docs.flexera.com release notes page from the sitemap; contentSha256 of the text -> last_changed_at',
    upsertKey: 'url',
  },
  {
    platformType: 'FlexeraCommunity',
    datasetKey: 'cases',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: "shared.cases (case_source 'Flexera')",
    keyMapping: 'Sent in every 30 minutes by the Flexera case job (headless browser sign-in): caseNumber -> vendor_case_ref / case_number; subject -> short_description; status -> state; isClosed -> is_active',
    upsertKey: "(case_source='Flexera', vendor_case_ref)",
  },
  {
    platformType: 'CustomRest',
    datasetKey: 'records',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.connector_records (staging-only; read via GET /api/connector-data)',
    keyMapping: 'Arbitrary JSON payload indexed by external_id, account_id, payload_sha256',
    upsertKey: '(connection_id, dataset_key, external_id)',
  },
  {
    platformType: 'MicrosoftGraph',
    datasetKey: 'users_presence',
    direction: 'LiveReadOnly',
    stagingTable: 'None',
    canonicalTargets: 'None (ephemeral live read only; zero DB persistence)',
    keyMapping: 'Never persisted to PostgreSQL (GDPR & mail/chat exclusion invariant)',
    upsertKey: 'N/A',
  },
];

export const DB_MIGRATIONS: MigrationRow[] = [
  { script: 'db/001_schemas_and_roles.sql', scope: 'Foundation', summary: 'Creates shared, samsync, orbit, platform schemas and base least-privilege DB roles.' },
  { script: 'db/002_init_40_tables.sql', scope: 'Core Platform', summary: 'Initializes canonical 40-table model across all four schemas with strict FK boundaries.' },
  { script: 'db/003_role_permissions.sql .. 010', scope: 'Permissions & ORBIT', summary: 'Hardens role grants, ORBIT read snapshots, impersonation, and reporting extensions.' },
  { script: 'db/011_admin_console_and_shared_pages.sql', scope: 'Admin Console', summary: 'Adds shared.page_overrides, shared.custom_pages, shared.impersonation_handoffs, and expands ck_audit_log_source_app with admin.' },
  { script: 'db/012_connector_platform.sql', scope: 'Connector Control Plane', summary: 'Expands shared.platform_connections and ck_cases_source; adds shared.connection_datasets, shared.connector_records, platform.connection_secrets, platform.connector_test_logs, platform.outbound_sync_jobs.' },
  { script: 'db/021_flexera_release_notes.sql', scope: 'Connector Control Plane', summary: 'Allows platform_type FlexeraDocs and adds shared.vendor_release_notes (one row per Flexera release notes page, keyed by URL).' },
  { script: 'db/022_flexera_community_cases.sql', scope: 'Connector Control Plane', summary: "Allows platform_type FlexeraCommunity and case_source 'Flexera', and indexes Flexera cases by case number." },
  { script: 'db/013_document_generator.sql', scope: 'Documents', summary: 'Document templates, themes, assets and immutable document snapshots (versions and frozen Final revisions).' },
  { script: 'db/014 .. 020', scope: 'Accounts & ORBIT', summary: 'Password rules, account dropdown lookups and people lists, ORBIT account indicators and reads, account retirement, Snow Atlas health reads.' },
  { script: 'db/023 .. 027', scope: 'Cases', summary: 'Snow Atlas reads for SAMSync, vendor case flag and ServiceNow updated time, release note saving, customer (vendor) reference, ServiceNow assignee.' },
  { script: 'db/028 .. 031', scope: 'HOT customers & users', summary: 'HOT customer history, RAG levels and reasons, ORBIT reads of HOT customers, user sub-role.' },
  { script: 'db/032_app_data_mode.sql', scope: 'Platform', summary: 'shared.app_settings and the live/demo data_mode switch (issue #140).' },
  { script: 'db/033_case_ai_summaries.sql', scope: 'Cases (AI)', summary: 'shared.case_summaries (latest AI summary per case) and the ai_summaries_mode / ai_summaries_daily_limit settings (issue #141).' },
  { script: 'db/034_case_categories.sql', scope: 'Cases (AI)', summary: 'Category, subcategory and who set them (AI or User) on shared.cases.' },
  { script: 'db/035_renewal_workbench.sql', scope: 'Pending release', summary: 'Owner, next action, due date and outcome on renewals.' },
  { script: 'db/036_document_review.sql', scope: 'Pending release', summary: 'Review status, reviewer, review time and note on documents.' },
  { script: 'db/037_document_versions.sql', scope: 'Pending release', summary: 'Major.minor version numbers and change reason. Renumbers existing versions; redeploying old code does not undo it.' },
  { script: 'db/038_renewal_product_allocations.sql', scope: 'Pending release', summary: 'Licence count per product on a renewal. Run before the new code.' },
  { script: 'db/039_account_activities.sql', scope: 'Pending release', summary: 'samsync.account_activities table for the activity log. Run before the new code.' },
  { script: 'db/040_user_session_version.sql', scope: 'Pending release', summary: 'shared.users.session_version, used to end sessions. Run before the new code, or sign-in fails.' },
  { script: 'db/041_statement_of_work_type.sql', scope: 'Pending release', summary: 'Adds the Statement of Work document type. Without it the Statement of Work template is not seeded.' },
  { script: 'db/042_xensam_and_cco_connections.sql', scope: 'Pending release', summary: 'Allows platform_type FlexeraCCO and Xensam, so their sign-ins can be saved and tested. Nothing is read from them yet.' },
  { script: 'db/044_resolved_closed_cases_inactive.sql', scope: 'Pending release', summary: 'Marks cases whose state is Resolved or Closed as inactive. Data only; safe to re-run.' },
  { script: 'db/045_one_built_in_rule_per_job.sql', scope: 'Pending release', summary: 'Allows one built-in automation rule per job; any duplicate is switched off and kept as a custom rule. Safe to re-run.' },
  { script: 'db/046_contact_stakeholders.sql', scope: 'Pending release', summary: 'Stakeholder role and influence on contacts. Run before the new code.' },
  { script: 'db/047_escalation_engine_grants.sql', scope: 'Pending release', summary: 'Lets the automation engine read HOT customers and their owners for escalations (issue #150). Grants only; safe to re-run.' },
  { script: 'db/048_servicenow_not_sent.sql', scope: 'Pending release', summary: 'ServiceNow requests are kept as NotSent (nothing is sent) and the placeholder servicenow.cases job is removed. Run before the new code.' },
  { script: 'db/051_servicenow_codes_orbit_requests.sql', scope: 'Pending release', summary: 'Adds the ServiceNow code mapping table and lets ORBIT add NotSent requests to the outbound list. Run before the new code.' },
  { script: 'AdminSchemaBootstrapService.cs', scope: 'Startup Safety Net', summary: 'Idempotently verifies 011 and 012 objects + role grants on Admin.Api PostgreSQL startup.' },
];

export const RUNBOOK_COMMANDS: RunbookItem[] = [
  {
    id: 'health-status',
    category: 'Health & Inventory',
    title: 'Check All Dev Container Apps & Live Health Endpoints',
    description: 'Inspect running replicas, deployed image digests/tags, and live PostgreSQL health across Admin, SAMSync, and ORBIT.',
    language: 'PowerShell 5.1',
    code: `$rg = "rg-samsync-orbit-dev-eu"
az containerapp list -g $rg --query "[].{Name:name, Status:properties.runningStatus, MinReplicas:properties.template.scale.minReplicas, Image:properties.template.containers[0].image}" -o table

foreach ($app in "ca-admin-dev", "ca-samsync-site-dev", "ca-orbit-site-dev") {
  $fqdn = az containerapp show -g $rg -n $app --query properties.configuration.ingress.fqdn -o tsv
  Invoke-RestMethod "https://$fqdn/api/health" | ConvertTo-Json -Compress
}`,
  },
  {
    id: 'release-order',
    category: 'Deploy & Build',
    title: 'Release Order: Database Scripts, Settings, Then Images',
    description: 'Run new db scripts on live and demo before deploying code that needs them (035 to 040 for the pending release). apply-db.ps1 asks for the database password. -DryRun and -Baseline are pending release. -Baseline marks every listed script as run without running any, so for this release run 035 to 040 on each database first, check they are there, then -Baseline, then -DryRun (every line Skip). Never -Baseline a database that is missing a listed script. After that, a normal run applies only new scripts. Before the first admin sign-in on a new database, set Bootstrap__AdminEmails on the SAMSync API (pending release).',
    language: 'PowerShell 5.1',
    code: `$server = "<postgres-server-name>"
$rg = "rg-samsync-orbit-dev-eu"

# This release only (first run of migration tracking): 035 to 040 straight onto each database (needs psql),
# then record every script, then check nothing is pending. Full steps and a check query: PR #216.
$sec = Read-Host -AsSecureString 'pgadmin password'
$env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
foreach ($db in 'samsync_orbit_dev', 'samsync_orbit_demo') {
  foreach ($n in '035','036','037','038','039','040') {
    psql "host=$server.postgres.database.azure.com port=5432 dbname=$db user=pgadmin sslmode=require" -v ON_ERROR_STOP=1 -f (Get-Item ".\\db\\$($n)_*.sql").FullName
    if ($LASTEXITCODE) { throw "$n failed on $db" }
  }
}
Remove-Item Env:PGPASSWORD
.\\db\\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -Baseline
.\\db\\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -Demo -Baseline
.\\db\\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -DryRun
.\\db\\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -Demo -DryRun

# Later releases: apply new scripts, live then demo
.\\db\\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg
.\\db\\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -Demo

# Pending release: first admin accounts for a new database
az containerapp update -g $rg -n ca-samsync-api-dev --set-env-vars "Bootstrap__AdminEmails=<comma-separated admin addresses>"

# Before the new images: AUTH_SIGNING_KEY (32+ characters) must be set on the SAMSync API, admin console and ORBIT,
# or the first two will not start. Then deploy the SAMSync API before the admin console, then ORBIT and the engines.
# Deploy the API and web app together.

# The site images now listen on 8080: change the port in the same step as the image
az containerapp ingress update -g $rg -n ca-samsync-site-dev --target-port 8080
az containerapp ingress update -g $rg -n ca-orbit-site-dev --target-port 8080

# One release later (at least 30 days): stop accepting old-style tokens on the SAMSync API, admin console and ORBIT
az containerapp update -g $rg -n ca-samsync-api-dev --set-env-vars "AUTH_ACCEPT_LEGACY_SIGNATURES=false"
az containerapp update -g $rg -n ca-admin-dev --set-env-vars "AUTH_ACCEPT_LEGACY_SIGNATURES=false"
az containerapp update -g $rg -n ca-orbit-api-dev --set-env-vars "AUTH_ACCEPT_LEGACY_SIGNATURES=false"`,
  },
  {
    id: 'probes-alerts',
    category: 'Health & Inventory',
    title: 'Health Probes and Alerts',
    description: 'Container Apps health probes for every app are pending release; where health depends on the database, liveness only checks the port so an outage does not restart apps. The notification engine sends alerts, including connector circuit-open, to an optional Teams or Slack webhook set at deploy time. Also pending release: Azure alerts and a warning before the daily log cap (infra/monitoring.bicep, emailed only when an alert address is given).',
    language: 'PowerShell 5.1',
    code: `$rg = "rg-samsync-orbit-dev-eu"
# Pending release: add alerts without touching the apps
az deployment group create -g $rg --template-file infra/monitoring.bicep --parameters logAnalyticsName=<workspace> postgresServerName=<server> alertEmail=<address>
az monitor log-analytics workspace update -g $rg -n <workspace> --quota 0.5

az containerapp revision list -g $rg -n ca-samsync-api-dev --query "[].{Revision:name, Active:properties.active, Health:properties.healthState}" -o table
az containerapp logs show -g $rg -n ca-notify-engine-dev --tail 60 --type console`,
  },
  {
    id: 'logs-tail',
    category: 'Logs & Troubleshooting',
    title: 'Stream Recent Console Logs per Container App',
    description: 'View the latest console logs for Admin Console, Automation Connector Worker, or API backends.',
    language: 'PowerShell 5.1',
    code: `$rg = "rg-samsync-orbit-dev-eu"
az containerapp logs show -g $rg -n ca-admin-dev --tail 60 --type console
az containerapp logs show -g $rg -n ca-auto-engine-dev --tail 60 --type console
az containerapp logs show -g $rg -n ca-samsync-api-dev --tail 60 --type console
az containerapp logs show -g $rg -n ca-orbit-api-dev --tail 60 --type console`,
  },
  {
    id: 'poller-job',
    category: 'Connector Polling & Cron',
    title: 'Trigger & Inspect Scheduled Connector Poller Job',
    description: 'Manually trigger job-connector-poller-dev immediately (instead of waiting for the 5-minute cron) and inspect execution status.',
    language: 'PowerShell 5.1',
    code: `$rg = "rg-samsync-orbit-dev-eu"
az containerapp job show -g $rg -n job-connector-poller-dev --query "{State:properties.provisioningState, Cron:properties.configuration.scheduleTriggerConfig.cronExpression, Image:properties.template.containers[0].image}" -o json
az containerapp job start -g $rg -n job-connector-poller-dev
az containerapp job execution list -g $rg -n job-connector-poller-dev --query "[].{Execution:name, Status:properties.status, Start:properties.startTime, End:properties.endTime}" -o table`,
  },
  {
    id: 'ghcr-deploy',
    category: 'Deploy & Build',
    title: 'Publish :sha-<short> Images from main & Roll Out',
    description: 'Images are published on a schedule from main. To deploy sooner, run the publish workflow on main, then pin each app to the new tag. Prerequisites: gh and az signed in, Contributor on the resource group. Rollback: see "Pin Container Apps Back".',
    language: 'PowerShell 5.1',
    code: `git fetch origin
$sha = (git rev-parse --short origin/main).Trim()
gh workflow run build-containers.yml --ref main
gh run watch (gh run list --workflow build-containers.yml --limit 1 --json databaseId -q ".[0].databaseId")

# After the run succeeds, pin only the apps that changed:
$rg = "rg-samsync-orbit-dev-eu"
az containerapp update -g $rg -n ca-samsync-api-dev --image "ghcr.io/owxn-r6/samsync-api:sha-$sha" -o none
az containerapp update -g $rg -n ca-samsync-site-dev --image "ghcr.io/owxn-r6/samsync-site:sha-$sha" -o none
az containerapp update -g $rg -n ca-auto-engine-dev --image "ghcr.io/owxn-r6/samsync-automation:sha-$sha" -o none
az containerapp update -g $rg -n ca-admin-dev --image "ghcr.io/owxn-r6/samsync-admin:sha-$sha" -o none
# ORBIT images come from orbit-build.yml (run it the same way)`,
  },
  {
    id: 'rotate-secret',
    category: 'Secret Management',
    title: 'Replace CONNECTOR_ENCRYPTION_KEY (Without Echoing)',
    description: 'This creates a NEW key: every saved connection credential must be re-entered afterwards. Both ca-admin-dev and ca-auto-engine-dev must get the same value.',
    language: 'PowerShell 5.1',
    code: `$rg = "rg-samsync-orbit-dev-eu"
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$encKey = [Convert]::ToBase64String($bytes)

# Apply to BOTH ca-admin-dev and ca-auto-engine-dev before re-saving credentials
az containerapp secret set -g $rg -n ca-admin-dev --secrets "connector-encryption-key=$encKey" -o none
az containerapp secret set -g $rg -n ca-auto-engine-dev --secrets "connector-encryption-key=$encKey" -o none
$encKey = $null; [Array]::Clear($bytes, 0, $bytes.Length)

$revAdmin = (az containerapp revision list -g $rg -n ca-admin-dev --query "[?properties.active].name | [0]" -o tsv).Trim()
$revAuto = (az containerapp revision list -g $rg -n ca-auto-engine-dev --query "[?properties.active].name | [0]" -o tsv).Trim()
az containerapp revision restart -g $rg -n ca-admin-dev --revision $revAdmin
az containerapp revision restart -g $rg -n ca-auto-engine-dev --revision $revAuto`,
  },
  {
    id: 'rollback',
    category: 'Rollback',
    title: 'Roll Container Apps Back to an Earlier Commit',
    description: 'rollback-dev.ps1 points the SAMSync site, API and both engines at the sha- images of an earlier commit. Roll the Admin console back with az. Database changes are not undone.',
    language: 'PowerShell 5.1',
    code: `$sha = "<last-good-short-sha>"
.\\infra\\rollback-dev.ps1 -Sha $sha -ResourceGroupName rg-samsync-orbit-dev-eu
az containerapp update -g rg-samsync-orbit-dev-eu -n ca-admin-dev --image "ghcr.io/owxn-r6/samsync-admin:sha-$sha"`,
  },
];

export const REPO_MODULES: RepoModuleRow[] = [
  { path: 'backend/SamSyncOrbit.SharedData/', stack: '.NET 10 EF Core', responsibility: 'Shared entities, PlatformDbContext, snake_case digit overrides, IOutboundSyncDispatcher.' },
  { path: 'backend/SamSyncOrbit.Connectors/', stack: '.NET 10 Library', responsibility: 'IConnectorSecretStore (AES-GCM & Key Vault), OutboundUrlValidator (SSRF), ConnectorDatasetCatalog, adapters.' },
  { path: 'backend/SamSync.Automation/', stack: '.NET 10 Worker/API', responsibility: 'ConnectorSyncWorker, ConnectorUpsertPipeline, Force Test endpoints, RPM limiter, circuit breaker, outbound dispatch.' },
  { path: 'backend/Admin.Api/', stack: '.NET 10 Web API', responsibility: 'Unified Admin Control Plane backend, cookie auth, impersonation issue, schema bootstrap, AutoEngine proxy.' },
  { path: 'backend/SamSync.Api/', stack: '.NET 10 Web API', responsibility: 'SAMSync 2.0 domain API, shared page reads, read-only GET /api/connector-data, ServiceNow outbox enqueue.' },
  { path: 'orbit/src/Orbit.Web/', stack: '.NET 10 Web API', responsibility: 'ORBIT telemetry overlay read model, read-only GET /api/connector-data, ServiceNow case creation + dedupe.' },
  { path: 'backend/SamSync.Notifications/', stack: '.NET 10 Worker', responsibility: 'Outbox notification dispatcher triggered by internal engine wakeups.' },
  { path: 'admin-frontend/', stack: 'React 18 + Vite 6 + TS', responsibility: 'Admin Console UI compiled into Admin.Api/wwwroot (Users, API, Automation, Page Studio, Connections, Audit, Docs).' },
  { path: 'frontend/ & orbit-frontend/', stack: 'React + Vite', responsibility: 'SAMSync 2.0 workspace UI and ORBIT executive dashboard UI.' },
  { path: 'db/001..040 + apply-db.ps1', stack: 'PostgreSQL 16 DDL', responsibility: 'Versioned idempotent SQL migrations and explicit CONNECTOR_TABLE_MAPPING.md ledger.' },
  { path: 'infra/main.bicep + *.bicepparam', stack: 'Azure Bicep', responsibility: 'ACA Environment, PostgreSQL, Key Vault RBAC, Managed Identities, Consumption Scheduled Job.' },
];

export const LOCAL_VERIFY_SCRIPT = `git branch --show-current
dotnet build SamSync.sln -c Release --nologo
dotnet test SamSync.sln -c Release --no-build --logger "console;verbosity=minimal"
Push-Location admin-frontend; npm.cmd run build; Pop-Location
Push-Location frontend; npm.cmd test; npm.cmd run lint; npm.cmd run build; Pop-Location
$env:POSTGRES_ADMIN_PASSWORD = 'local-bicep-check'
az bicep build --file infra/main.bicep --stdout | Out-Null
az bicep build-params --file infra/dev-free.bicepparam --stdout | Out-Null
az bicep build-params --file infra/enterprise.bicepparam --stdout | Out-Null`;
