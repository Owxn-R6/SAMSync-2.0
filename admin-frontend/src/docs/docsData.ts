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
  group: 'External Ingress' | 'Internal ACA Mesh' | 'Data & Vault' | 'External Platforms' | 'Monitoring';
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
    subtitle: 'Recent changes to Sync and the Admin console, newest first. "Pending release" means not yet deployed.',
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
    subtitle: 'Container apps and jobs, how they talk, ingress boundaries, Dev vs Prod settings, and live health wiring. Checked against infra/main.bicep.',
    keywords: [
      'architecture',
      'topology',
      'containers',
      'ca-admin',
      'samsync',
      'orbit',
      'auto-engine',
      'notify-engine',
      'job-connector-poller',
      'bicep',
      'dev',
      'enterprise',
      'minReplicas',
      'scale to zero',
      'pdf-renderer',
      'flexera',
      'storage',
      'log analytics',
      'alerts',
      'probes',
      'data-versions',
      'cache',
      'app_events',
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
      'demo',
      'live',
      'app_events',
      'bulk_import_batches',
      'orbit owned',
      'database explorer',
      'dataset_poll_runs',
      'raised_via',
      'problems',
      'vendor_case_links',
      'password_links',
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
      'retention',
      'anonymise',
      'legal hold',
    ],
  },
  {
    id: 'connectors',
    title: 'Connector Polling & Sync Flow',
    shortTitle: 'Connectors & Sync',
    subtitle: 'Scheduled 5-minute polling, on-demand Force Test, staging hashes, circuit breaker, and the ServiceNow not-sent list. Connections are set up only under Connections.',
    keywords: [
      'connector',
      'onboarding',
      'not sent',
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
      'automatic raising',
      'rule builder',
      'webhook',
      'email',
      'data sets',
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
  { status: 'Pending release', title: 'Project time, warnings and leaver flags', detail: 'Consultants record the time each task took. A project shows planned, used and left, is flagged when it may run out of time, and is flagged when its consultant or CJT has left or moved team. A daily in-app message tells the CJT, consultant and Leads. Needs db script 170.' },
  { status: 'Pending release', title: 'Projects follow their statement of work', detail: 'The statement of work drives a new project\'s tasks, and every project has a CJT who manages it. Hours can be part hours. Needs db scripts 168 and 169.' },
  { status: 'Pending release', title: 'Server monitor updates and history', detail: 'Admins approve signed Sync Service Monitor releases (test group first) and push settings without connecting to each server. Server detail in Estate Health shows 30 days of highest CPU and memory; readings older than 90 days are deleted. Updates need db script 166.' },
  { status: 'Pending release', title: 'Flexera release notes job removed', detail: 'The daily job never succeeded and its connector is gone too. "Send to Sync" is unchanged. An Azure deploy does not delete the old job, so it is deleted by hand.' },
  { status: 'Pending release', title: 'Live data lock', detail: 'Sync and ORBIT show demo data unless an Admin unlocks live in Settings with a separate unlock password. While locked, the Database explorer (live), imports, exports, server monitor and Connections are closed in the Admin console; monitors and jobs carry on. Forgotten unlock password: a database admin deletes the row (DELETE FROM platform.live_lock as the database owner), and any Admin then sets a new one. Needs db script 171, which sets demo the first time.' },
  { status: 'Pending release', title: 'Data retention and anonymising', detail: 'A nightly Data Retention rule (02:30 UK) anonymises or deletes personal data past the retention schedule, keeping the numbers for reports. Every data set is off until an Admin switches it on in Settings, Retention, which also has a Preview that changes nothing. Admins can export or anonymise a contact, a staff user or all people data of a customer, and put a customer on legal hold. Opt-outs stay blocked as a hash. See docs/data-retention.md. Needs db script 140.' },
  { status: 'Pending release', title: 'Problem records', detail: 'One issue hitting several customers is tracked as a problem in Sync, with its customer and vendor cases, an owner, root cause and workaround. An hourly rule suggests groups of similar open cases to accept or dismiss. Nothing is sent to ServiceNow. Needs db script 096.' },
  { status: 'Pending release', title: 'Vendor and customer cases linked', detail: 'A vendor case shows its customer cases and the reverse, from the Vendor Reference or linked by hand. Needs db script 095.' },
  { status: 'Pending release', title: 'Account emails', detail: 'Forgot password on the Sync and Admin console sign-in pages, set-your-password links for new users and reset links from the Admin console, sent through the Email connection. Needs db script 083 and the SAMSYNC_SITE_URL setting on the Sync API (main.bicep).' },
  { status: 'Pending release', title: 'Escalations measured in working hours', detail: 'ServiceNow cases with no reply from our team (a Sync user or a member of the case\'s assignment group; a customer\'s own comment does not count) are escalated after a limit in UK working hours by priority (half for HOT customers) to the Leads of the owner\'s team, who acknowledge them with a note. Needs db scripts 085 and 086.' },
  { status: 'Pending release', title: 'People, lists and dropdowns', detail: 'People are picked from Sync users (the Can be assigned to setting), Account Manager suggests names already in use and admins can merge two spellings, admins edit the Managed service type, Billing schedule and Customer activity type lists, and every dropdown can be filtered by typing. Needs db scripts 092, 098 and 099.' },
  { status: 'Pending release', title: 'Rules: ServiceNow case requests and run limits', detail: 'An app event rule can raise or update a ServiceNow case request, which only goes on the not sent list. Each rule has a most runs in an hour (60 unless changed, up to 1000) for schedule, event and API call runs; Run now is not limited. Needs db scripts 080 and 082.' },
  { status: 'Pending release', title: 'More than one replica', detail: 'Connector rate limits are counted in the database so replicas share them, and outbound jobs left by a stopped replica are claimed again. Health probes use /health/live and /health/ready, and prod parameters add a CPU scale rule. Needs db script 105.' },
  { status: 'Pending release', title: 'Own database login per app', detail: 'Scripts and Bicep support a database login for each app. Nothing changes until an operator switches it on (docs/runbooks/app-db-logins.md). Needs db scripts 087 and 088.' },
  { status: 'Pending release', title: 'Notifications and data quality fixes', detail: 'A notification with no active recipient is now skipped and audited instead of going to every Admin and Lead. Data quality flags renewals whose licence allocations do not add up and says how to fix each check. Needs db script 100.' },
  { status: 'Pending release', title: 'SAMSync is now called Sync', detail: 'Only the name people read changed: both apps, this console, emails and messages. Web addresses, sign-ins, container names, the database and API headers keep samsync, so nothing that connects to it needs changing.' },
  { status: 'Pending release', title: 'Timeline: notice served and project completed', detail: 'The customer timeline shows when a renewal\'s notice was served and when a project was completed. Only changes from now on have a date; earlier ones were never recorded. Needs db script 111.' },
  { status: 'Pending release', title: 'Database explorer', detail: 'Admin console Database page: live or demo schemas, tables, columns, keys, indexes, sizes and grants, plus the first 25 rows of a table. Read only, Admin only; secret-looking columns are left out and row previews are audited.' },
  { status: 'Pending release', title: 'Snow Atlas licences and device count', detail: 'A Snow Atlas reading fills in the device count unless someone typed one. New customers start with an empty count, and renewals no longer overwrite it. Licences can become customer products with renewals; for real tenants this is off unless SNOW_ATLAS_LICENCES_ENABLED=true, which no parameter file sets. Needs db scripts 072 and 073; 073 clears never-set device counts of exactly 1000.' },
  { status: 'Pending release', title: 'Raised via and Create case', detail: 'Every case shows where it was raised (Sync, ORBIT, ServiceNow customer or team, Vendor or Unknown). Health check advice has a Create case button; like ORBIT\'s requests it only goes on the not sent list. Needs db scripts 070 and 074.' },
  { status: 'Pending release', title: 'Poll all now runs in the background', detail: 'The Data sets tab shows live progress per data set. The run carries on if you leave the page and another replica resumes it if one stops. Needs db script 078.' },
  { status: 'Pending release', title: 'ORBIT: Team Day and fuller Customer health', detail: 'A Team Day story of the last months, first-found dates for problems, and every Flexera customer on Customer health, with no score made up for those without one.' },
  { status: 'Pending release', title: 'Rule builder: ORBIT health changes', detail: 'A rule can start when a customer\'s ORBIT band changes or ORBIT\'s score for them falls, with the old and new band and score and ORBIT\'s weekly trend. Add a condition such as "Score change at most -10" to act only on bigger falls. Sync compares two of ORBIT\'s saved readings and scores nothing itself. Nothing is raised until an enabled rule listens. No db script.' },
  { status: 'Pending release', title: 'Rule builder: app events and record actions', detail: 'Rules can start when something happens in the app (case created, updated or closed, customer flagged HOT, document signed off, note added, renewal due or expired, task overdue) and act on that record: create a task, set a case field, add a note, escalate to the Leads, make the customer HOT. They can also send an email or call an outgoing webhook. A rule never runs for its own changes, chains stop at depth 3, and each rule has an hourly run limit (60 unless changed). Run now asks for a dry run first. Needs db scripts 063, 065 and 066.' },
  { status: 'Pending release', title: 'SOW items and history', detail: 'A project\'s SOW tab lists what the customer agreed to: devices, Extenders, connectors and anything else, what was left out and why, and who agreed it and when. Lines can only be added; a mistake is taken back with a reason. ORBIT compares it with what Snow Atlas says is there (db/141).' },
  { status: 'Pending release', title: 'Import and mass update', detail: 'Admin console Import page for customers, contacts, consultancy projects and tasks, renewals and customer products from CSV or .xlsx (for example a Power Platform export), with a dry run, column mapping suggested by name, people and list lookups, and undo per batch. Mass update on the Sync Customers, Consultancy and Cases lists and the Contacts card. Both need the new Bulk data permission (Admin only). Needs db script 068.' },
  { status: 'Pending release', title: 'Faster lists', detail: 'The browser asks /api/data-versions first and reloads only lists that changed. The Sync API keeps each list in memory per data mode and reads it again only when its write counter moves (or after 5 minutes). Notes load per record.' },
  { status: 'Pending release', title: 'Connections list view and default data sets', detail: 'Connections can be shown by category or as one list. A new connection can create its default data sets. The Data sets tab can show every customer at once, with Poll all now. A new customer can be created from the customer dropdown.' },
  { status: 'Pending release', title: 'Automatic raising', detail: 'On the ServiceNow page under Connections, an admin can let ORBIT raise cases for new problems by itself: which customers, which problems and how many a day. Off until switched on, and the cases only go on the not sent list, marked as raised automatically. Anything ORBIT is unsure about, or a daily limit holds back, stays in its Ready to raise list for a person. Requests from ORBIT now carry ServiceNow ids where there is exactly one match, and a problem that comes back after its case closed gets a new one. The ServiceNow codes table can be filled in from the cases already brought in. Needs db script 069.' },
  { status: 'Pending release', title: 'Everyday fixes', detail: 'Vendor cases hidden by default with a Show vendor cases toggle; each Snow Atlas Extender coloured green, amber or red; stricter checks on customer, consultancy, renewal and document saves; retired Managed Service Types removed from demo data (db script 067).' },
  { status: 'Pending release', title: 'Bicep matches dev', detail: 'main.bicep now describes the running dev environment, so deploy.ps1 -Infrastructure only removes settings that are meant to go (the first run needs -AllowRemove).' },
  { status: 'Released', title: 'ORBIT on the shared tables', detail: 'ORBIT keeps no customers, contacts or cases of its own: it reads the shared tables and keeps only its own settings, scores and SAM Intelligence months, keyed by customer. ORBIT has no connections or keys of its own. db scripts 056 to 062.' },
  { status: 'Released', title: 'Demo shares reference data', detail: 'In demo mode only customer data comes from the demo database. Release notes, products, lookups, document templates, Page Studio, calendar rules and ServiceNow codes are read from and saved to live.' },
  { status: 'Released', title: 'Removed resources', detail: 'n8n, Application Insights, Service Bus, the container registry and the unused private endpoint switch are gone from Bicep. Messaging uses the PostgreSQL outbox and images come from GHCR. Tokens signed the old way are refused.' },
  { status: 'Released', title: 'Database connection caps', detail: 'Every app caps its connection pool, because the dev server allows 50 connections.' },
  { status: 'Released', title: 'Connections in one place', detail: 'Every platform, including email, chat alerts, Azure OpenAI and the Flexera Community sign-in, is set up and tested under Connections. ORBIT and Sync have no connection forms of their own.' },
  { status: 'Released', title: 'Rule builder', detail: 'Scheduled and "API call comes in" automation rules are built from When, If and Then fields, with a test run and a history per rule.' },
  { status: 'Released', title: 'Weekly owner digest', detail: 'Account owners get a summary on Mondays at 07:30 (UK).' },
  { status: 'Released', title: 'Stakeholders and escalations', detail: 'Contact role and influence with champion and decision maker at-risk warnings, alerts to the customer\'s account owner (or the Leads) when one is removed, inactive in ServiceNow or quiet, each contact\'s last spoke to from the activity log, and escalation of quiet cases and HOT customers to owners, then Leads.' },
  { status: 'Released', title: 'ServiceNow is not sent', detail: 'Changes and new cases for ServiceNow are listed as not sent. Nothing is written to ServiceNow.' },
  { status: 'Released', title: 'One deploy path', detail: 'infra/deploy.ps1 releases dev, test or prod.' },
  { status: 'Released', title: 'Customer health score', detail: 'The score out of 100 and its colour come from ORBIT, so both apps always show the same one. Sync lists its own warning signs beside it; admins set when those show on the Admin console Settings page.' },
  { status: 'Released', title: 'My work', detail: 'Mine / Team switch on Home and "Mine" filters on Customers, Cases, Tasks and Consultancy, remembered in saved views.' },
  { status: 'Released', title: 'Activity log, timeline and last touch', detail: 'Log calls, meetings, emails and QBRs on a customer with follow-ups; Customers shows Last Touch; one newest-first history per customer.' },
  { status: 'Released', title: 'Case analytics and data quality', detail: 'A Case analytics tab on Reports with CSV export, and a Data quality page for Admin and Lead.' },
  { status: 'Released', title: 'Renewal workbench, document review and versions', detail: 'Owner, next action and outcome on renewals with licence allocations; submit, return, approve and sign off documents; issued Finals are locked and versions are major.minor.' },
  { status: 'Released', title: 'Statement of Work engine, phase 1', detail: 'Template blocks can show or hide based on answers, and print answers in text.' },
  { status: 'Released', title: 'Phones, tablets and ORBIT look', detail: 'Sync fits phone and tablet screens and borrows ORBIT number tiles, list rows and lit bars.' },
  { status: 'Released', title: 'Security and sign-in', detail: 'Security headers, health probes, non-root site containers, rate limiting, attachment checks, a separate key per kind of token, a request header on Admin console changes, and sign-out everywhere.' },
  { status: 'Released', title: 'Monitoring', detail: 'Azure metric alerts and a warning at 80% of the daily log cap (0.3 GB in dev), in infra/monitoring.bicep. No app telemetry.' },
  { status: 'Released', title: 'AI case summaries and categories', detail: 'Optional, controlled from the Admin console Settings page with a daily limit.' },
  { status: 'Released', title: 'Live / demo data switch', detail: 'Demo data lives in a separate database.' },
  { status: 'Released', title: 'HOT customers, saved views, product releases', detail: 'HOT history with RAG levels, saved list filters, safer CSV export and Flexera release versions.' },
];

export const FEATURE_ROWS: { area: string; what: string; who: string }[] = [
  { area: 'Home and My work', what: 'Dashboard with Mine / Team switch, renewal follow-ups, my follow-ups and at-risk customers. "Mine" matches your customer account roles, assigned cases and tasks.', who: 'Everyone. Support, Consultant and CJT start on Mine.' },
  { area: 'Customer health score', what: 'ORBIT\'s score: 75 and up is Green, 50 to 74 Amber, below 50 Red. Not scored until ORBIT has a Snow Atlas reading. Warning signs beside it: urgent or old cases, case spikes, near renewals, renewals at risk or lost, quiet contacts, no logged activity, a falling score and HOT.', who: 'Everyone reads; Admin sets when warning signs show.' },
  { area: 'Activity log', what: 'Calls, meetings, emails, QBRs, workshops and site visits with follow-ups. Drives Last Touch.', who: 'Customer editors log; the author, Admin or Lead change or delete.' },
  { area: 'Timeline', what: 'Customer tab listing cases, HOT, renewals (started, notice served, ended), projects (booked, completed), final documents, notes and logged activities, with type and date filters.', who: 'Everyone.' },
  { area: 'Renewal workbench', what: 'Owner, next action and due date, outcome (Open, Renewed, At risk, Lost, Deferred) and a follow-up thread.', who: 'Renewal editors.' },
  { area: 'Case analytics', what: 'Reports tab: cases opened and closed, ageing, time to close and top customers, with CSV export.', who: 'Everyone who can read cases.' },
  { area: 'Data quality', what: 'Counts of records that need fixing, with a link to each and how to fix it.', who: 'Admin and Lead.' },
  { area: 'Problem records', what: 'One issue across several customers, with linked cases, status, root cause and workaround, and suggested groups to accept or dismiss. Never sent to ServiceNow. Pending release.', who: 'Everyone who can read cases; Admin, Lead, Support and CJT create and update; Admin and Lead delete or unlink.' },
  { area: 'Vendor case links', what: 'Vendor and customer cases show each other, from the Vendor Reference or linked by hand. Pending release.', who: 'Everyone reads; Admin, Lead, Support and CJT link; Admin, Lead and Support unlink.' },
  { area: 'Account emails', what: 'Forgot password, set-your-password and reset links. Only a hash of each link is stored. Pending release.', who: 'Everyone; Admin sends links from the Admin console.' },
  { area: 'Document review and versions', what: 'The author submits; an Admin or Lead who did not write it approves or returns it. Issued Finals are locked; a new version needs a reason.', who: 'Document writers submit; Admin and Lead approve.' },
  { area: 'Statement of Work', what: 'A questions form on the document, with show-when rules and answer placeholders in templates.', who: 'Template and document authors.' },
  { area: 'Project time', what: 'Planned, used and left hours on a project, warnings before it runs out, and a flag when its consultant or CJT has left. Pending release.', who: 'Everyone reads; task editors enter time.' },
  { area: 'Estate Health and server monitor', what: 'Servers that report through the Sync Service Monitor, with 30 days of CPU and memory. Admins approve monitor releases and push settings from Connections. Pending release.', who: 'Everyone reads; Admin manages releases.' },
  { area: 'Mobile layout', what: 'Menus, tables and forms adapt to phone and tablet widths.', who: 'Everyone.' },
  { area: 'Import and mass update', what: 'Admin console Import page (CSV or .xlsx, dry run, undo per batch) and mass update on Sync lists. All or nothing, audited per record. Pending release.', who: 'Admin only (Bulk data permission, never API clients).' },
  { area: 'Database explorer', what: 'Live or demo database structure and a read-only preview of a table\'s first 25 rows, without secret-looking columns. No free-text SQL. Pending release.', who: 'Admin (Admin console).' },
  { area: 'Raised via and Create case', what: 'Cases show where they were raised. Health check advice can create a case, which goes on the not sent list. Pending release.', who: 'Everyone reads; Admin, Lead, Support and CJT create cases.' },
  { area: 'Automation rules', what: 'When (schedule, API call, app event, by hand), If (AND/OR conditions) and Then (notify, email, outgoing webhook, record actions, and a ServiceNow case request that goes on the not sent list and is never sent). New rules start switched off.', who: 'Admin (Admin console).' },
  { area: 'Connections', what: 'Every outside system, including email, chat alerts, Azure OpenAI and outgoing webhooks, with data sets, Test and Poll now. ORBIT and Sync have no connection forms.', who: 'Admin (Admin console).' },
];

export const ROLE_ROWS: { action: string; roles: string }[] = [
  { action: 'Read customers, renewals, cases, documents, tasks, consultancy', roles: 'All six roles' },
  { action: 'Edit customers and renewals', roles: 'Admin, Lead, Consultant, Support, CJT' },
  { action: 'Retire or reinstate a customer', roles: 'Admin, Lead, CJT' },
  { action: 'Delete a customer; manage users', roles: 'Admin' },
  { action: 'Edit cases and ServiceNow mappings', roles: 'Admin, Lead, Support, CJT' },
  { action: 'Create and update problem records', roles: 'Admin, Lead, Support, CJT' },
  { action: 'Delete a problem record or unlink its cases', roles: 'Admin, Lead' },
  { action: 'Unlink a vendor case from a customer case', roles: 'Admin, Lead, Support' },
  { action: 'Acknowledge an escalation', roles: 'Admin, Lead' },
  { action: 'Edit consultancy projects', roles: 'Admin, Lead, Consultant, CJT' },
  { action: 'Add to a project\'s SOW history (nobody can change or delete it)', roles: 'Admin, Lead, Consultant, CJT' },
  { action: 'See revenue and gross profit', roles: 'Admin, Lead, CJT (API clients need consultancy:finance)' },
  { action: 'Edit tasks', roles: 'Admin, Lead, Consultant, CJT' },
  { action: 'Create and edit documents', roles: 'Admin, Lead, Consultant, CJT' },
  { action: 'Delete renewals, projects, tasks, documents and cases', roles: 'Admin, Lead' },
  { action: 'Import and mass update (Bulk data)', roles: 'Admin' },
  { action: 'Set a customer\'s contracted hours', roles: 'Admin, Lead' },
  { action: 'Delete a server', roles: 'Admin' },
  { action: 'Admin console', roles: 'Admin' },
  { action: 'Approve documents; data quality', roles: 'Admin, Lead' },
  { action: 'Post notes', roles: 'Admin, Lead, Consultant, Support, CJT' },
  { action: 'Delete notes', roles: 'Own notes: the author (not CJT). Any note: Admin, Lead' },
];

export const TOPOLOGY_NODES: Record<string, TopologyNodeDetail> = {
  'ca-admin': {
    id: 'ca-admin',
    name: 'Admin console (ca-admin-dev)',
    group: 'External Ingress',
    ingress: 'External HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-admin:sha-<short>',
    identity: 'mi-admin-api-{env}',
    authBoundary: 'AUTH_SIGNING_KEY HMAC cookie + Admin role policy; zero access for non-Admin roles',
    keyConfig: ['ConnectionStrings__Default / __Demo', 'AUTO_ENGINE_URL', 'NOTIFY_ENGINE_URL', 'PDF_RENDERER_URL', 'STORAGE_ACCOUNT_URL', 'SAMSYNC_SITE_URL', 'CONNECTOR_ENCRYPTION_KEY / KEY_VAULT_URL'],
    healthPath: '/api/health',
    cliCommand: 'az containerapp show -g rg-samsync-orbit-dev-eu -n ca-admin-dev -o table\naz containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-admin-dev --tail 60 --type console',
    summary: 'Single-container Admin.Api + React SPA: Overview, Users & Access, API Access, Connections, Import, Rules, Scheduled jobs, Document Studio, Page Studio, Lists & templates, Settings, Audit log, Database and Documentation. Writes connector secrets; calls ca-auto-engine for tests, polls and rule runs; Run now starts the Container Apps jobs; publishes Service Monitor releases; a background worker does Poll all now runs. Import and Connections work on the live database and are closed while live data is locked.',
  },
  'ca-samsync-site': {
    id: 'ca-samsync-site',
    name: 'Sync Web & Proxy (ca-samsync-site-dev)',
    group: 'External Ingress',
    ingress: 'External HTTPS (:8080 -> proxy /api/*)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-site:sha-<short>',
    identity: 'Managed via Nginx reverse proxy',
    authBoundary: 'External TLS termination; proxies /api/* internally to ca-samsync-api',
    keyConfig: ['API_UPSTREAM_URL (ca-samsync-api internal address)', 'Nginx SPA fallback', 'allowedClientIp (empty: no IP restriction)'],
    healthPath: '/api/health',
    cliCommand: '$fqdn = az containerapp show -g rg-samsync-orbit-dev-eu -n ca-samsync-site-dev --query properties.configuration.ingress.fqdn -o tsv\nInvoke-RestMethod "https://$fqdn/api/health"',
    summary: 'Serves the Sync customer workspace SPA and proxies API calls to ca-samsync-api inside the Container Apps environment.',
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
    keyConfig: ['API_UPSTREAM_URL (ca-orbit-api internal address)', 'Nginx reverse proxy', 'allowedClientIp (empty: no IP restriction)'],
    healthPath: '/api/health',
    cliCommand: '$fqdn = az containerapp show -g rg-samsync-orbit-dev-eu -n ca-orbit-site-dev --query properties.configuration.ingress.fqdn -o tsv\nInvoke-RestMethod "https://$fqdn/api/health"',
    summary: 'Serves the ORBIT pages and forwards /api traffic to ca-orbit-api.',
  },
  'ca-samsync-api': {
    id: 'ca-samsync-api',
    name: 'Sync API (ca-samsync-api-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-api:sha-<short>',
    identity: 'mi-samsync-api-{env}',
    authBoundary: 'Shared signed cookies + API client auth; zero access to platform.connection_secrets or Key Vault connector secrets',
    keyConfig: ['ConnectionStrings__Default / __Demo', 'AUTH_SIGNING_KEY', 'NOTIFY_ENGINE_URL', 'PDF_RENDERER_URL', 'STORAGE_ACCOUNT_URL', 'ADMIN_CONSOLE_URL', 'ORBIT_SITE_URL', 'SAMSYNC_SITE_URL'],
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-samsync-api-dev --tail 60 --type console',
    summary: 'Core Sync backend over shared.* and samsync.* (live or demo per the data mode). Serves GET /api/data-versions and keeps each list in an in-memory cache keyed by data mode, writes platform.app_events in the same save, reads ORBIT health from orbit.account_indicators, and records ServiceNow changes (health check case requests through platform.record_servicenow_case_request), which are listed as not sent. Takes server monitor heartbeats and offers them signed updates. Always keeps one warm replica (syncApiMinReplicas) with 0.5 vCPU and 1 GiB.',
  },
  'ca-orbit-api': {
    id: 'ca-orbit-api',
    name: 'ORBIT API (ca-orbit-api-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/orbit-api:sha-<short>',
    identity: 'mi-orbit-api-{env}',
    authBoundary: 'Sync sign-in cookie (SameSite=Strict); one POST /api that only takes application/json; zero connector secret access',
    keyConfig: ['ConnectionStrings__Default / __Demo', 'AUTH_SIGNING_KEY', 'ORBIT_FIRST_ADMIN'],
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-orbit-api-dev --tail 60 --type console',
    summary: 'ORBIT API. Reads customers, contacts and cases from the shared tables and connector readings from orbit.platform_checks; works out the health score and saves its own data in orbit.* keyed by customer. ServiceNow case requests go through platform.record_orbit_servicenow_request and are listed as not sent. It talks only to PostgreSQL. One replica, because it keeps sign-ins in memory.',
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
    keyConfig: ['INTERNAL_SERVICE_KEY', 'CONNECTOR_ENCRYPTION_KEY / KEY_VAULT_URL', 'CONNECTOR_ALLOWED_PRIVATE_HOSTS', 'NOTIFY_ENGINE_URL', 'SAMSYNC_SITE_URL', 'SNOW_ATLAS_REAL_TENANTS'],
    healthPath: '/health',
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-auto-engine-dev --tail 80 --type console',
    summary: 'Connection tests, RPM-limited polling, staging-to-canonical upserts (including Snow Atlas device counts and licences) and circuit breaking; takes in Flexera job results (/api/connectors/ingest). Runs automation rules (schedule, API call, app events every 15 s), the daily and weekly digests, escalations (reading ServiceNow comment and work note writers, read only), problem suggestions and AI case summaries (Azure OpenAI). Outbound jobs for ServiceNow end as NotSent: sending is switched off.',
  },
  'ca-notify-engine': {
    id: 'ca-notify-engine',
    name: 'Notification Engine (ca-notify-engine-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only HTTPS (:8080)',
    port: '8080',
    image: 'ghcr.io/owxn-r6/samsync-notifications:sha-<short>',
    identity: 'mi-notify-engine-{env}',
    authBoundary: 'X-Internal-Key protected; reads platform.outbox_events; the Sync API and ca-auto-engine wake it after writing one',
    keyConfig: ['ConnectionStrings__Default', 'INTERNAL_SERVICE_KEY', 'CONNECTOR_ENCRYPTION_KEY (email and chat connection secrets)'],
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-notify-engine-dev --tail 60 --type console',
    summary: 'Delivers in-app notifications, emails (through the Email connection) and chat alerts (through the Chat alerts connection), including connector circuit-open alerts, and sends account emails at once without saving them (POST /api/account-email). Failed deliveries are kept; an event with no active recipient is skipped and audited.',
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
    name: 'Shared PostgreSQL 16 (samsync_orbit_{env} + samsync_orbit_demo)',
    group: 'Data & Vault',
    ingress: 'SSL/TLS (:5432)',
    port: '5432',
    image: 'Azure Database for PostgreSQL Flexible Server',
    identity: 'Today every app connects with the server admin login. The db scripts define role_admin_api, role_auto_engine, role_samsync_api, role_orbit_api, role_notify_engine and role_bi_ro, which apply once apps get their own logins (db/087 and deploy.ps1 -AppDbLogins, docs/runbooks/app-db-logins.md; not switched on)',
    authBoundary: 'Four schemas: shared, samsync, orbit, platform. Zero cross-schema FKs between samsync and orbit. The demo database holds made-up customers only; engines, connectors and jobs only ever see live.',
    keyConfig: ['Schema built by the numbered scripts in db/ (014 is run by hand), on live and demo', 'platform.connection_secrets granted only to role_admin_api & role_auto_engine', 'Dev: Standard_B1ms, 32 GB, 50 connections, pools capped per app'],
    cliCommand: 'az postgres flexible-server list -g rg-samsync-orbit-dev-eu --query "[].{name:name,fqdn:fullyQualifiedDomainName,state:state}" -o table',
    summary: 'One server for Sync, ORBIT, connector staging and the platform tables. 7-day backups, public access with the Allow Azure services rule.',
  },
  'secret-vault': {
    id: 'secret-vault',
    name: 'IConnectorSecretStore Vault',
    group: 'Data & Vault',
    ingress: 'Dev: platform.connection_secrets | Ent: Azure Key Vault',
    port: '443 / 5432',
    image: 'Pluggable provider in SamSyncOrbit.Connectors',
    identity: 'Dev: CONNECTOR_ENCRYPTION_KEY (32B AES-256-GCM) | Ent: Key Vault RBAC',
    authBoundary: 'Admin.Api writes; ca-auto-engine, ca-notify-engine (email and chat connections) read; the Flexera cases job asks the engine for its sign-in. SamSync.Api, Orbit.Api, BI and the browser never see plaintext secrets.',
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
    image: 'ServiceNow, Snow Atlas, Snow SLM, Aternity, Flexera (One, Community, CCO), Xensam, Custom REST, Microsoft Graph, Email (SMTP), chat and outgoing webhooks, Azure OpenAI',
    identity: 'OAuth2 Client Credentials / API Key / Bearer per connection',
    authBoundary: 'Pre-connect DNS pinning blocks loopback, 169.254.169.254 IMDS, link-local, and non-allowlisted RFC1918 targets.',
    keyConfig: ['Sliding-window rate_limit_rpm', 'Circuit opens after 5 consecutive failures'],
    cliCommand: '# Test from Admin console -> Connections -> Test / Test all',
    summary: 'Outside systems read on a schedule, plus the email, webhook and Azure OpenAI services the engines send to. Nothing is written to ServiceNow.',
  },
  'ca-pdf-renderer': {
    id: 'ca-pdf-renderer',
    name: 'PDF Renderer (ca-pdf-renderer-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Internal-only (:3000)',
    port: '3000',
    image: 'docker.io/gotenberg/gotenberg:8.15.2',
    identity: 'None',
    authBoundary: 'Internal only; no secrets and no database',
    keyConfig: ['Called through PDF_RENDERER_URL', 'Scales on HTTP requests'],
    healthPath: '/health',
    cliCommand: 'az containerapp logs show -g rg-samsync-orbit-dev-eu -n ca-pdf-renderer-dev --tail 60 --type console',
    summary: 'Turns document HTML into PDF for the Sync API and the Admin console.',
  },
  'job-flexera': {
    id: 'job-flexera',
    name: 'Flexera Cases Job (job-flexera-cases-dev)',
    group: 'Internal ACA Mesh',
    ingress: 'Scheduled job (*/30 * * * *)',
    port: 'N/A',
    image: 'ghcr.io/owxn-r6/samsync-flexera-cases:sha-<short>',
    identity: 'flexera-job-key and internal-service-key secrets; the engine gives it the Flexera Community sign-in',
    authBoundary: 'No ingress; a headless browser reads the Flexera Community and sends the results to ca-auto-engine (POST /api/flexera-job/cases with X-Job-Key; /api/connectors/ingest with X-Internal-Key where no job key is set)',
    keyConfig: ['AUTO_ENGINE_URL', 'FLEXERA_JOB_KEY', 'INTERNAL_SERVICE_KEY', 'No database connection and no CONNECTOR_ENCRYPTION_KEY'],
    cliCommand: 'az containerapp job execution list -g rg-samsync-orbit-dev-eu -n job-flexera-cases-dev -o table',
    summary: 'Flexera Community support cases every 30 minutes. Created when enableFlexeraJobs is true.',
  },
  storage: {
    id: 'storage',
    name: 'Blob Storage (Standard_LRS)',
    group: 'Data & Vault',
    ingress: 'HTTPS, TLS 1.2, no public blob access',
    port: '443',
    image: 'Containers: samsync-docs, samsync-imports, orbit-attachments, generated-files, monitor-releases',
    identity: 'Storage Blob Data Contributor: mi-samsync-api, mi-orbit-api (ORBIT does not use it today), mi-admin-api',
    authBoundary: 'Managed identity through STORAGE_ACCOUNT_URL',
    keyConfig: ['STORAGE_ACCOUNT_URL'],
    cliCommand: 'az storage account list -g rg-samsync-orbit-dev-eu --query "[].{name:name,sku:sku.name}" -o table',
    summary: 'Shared file storage for documents, imports, attachments, generated files and signed Service Monitor installers. Reads, writes and deletes are logged to Log Analytics.',
  },
  'log-analytics': {
    id: 'log-analytics',
    name: 'Log Analytics and Alerts (log-samsyncorbit-{env})',
    group: 'Monitoring',
    ingress: 'Container Apps environment logs',
    port: 'N/A',
    image: 'PerGB2018, 30-day retention, daily cap (dev 0.3 GB, prod 5 GB)',
    identity: 'Action group ag-samsync-{env} only when alertEmail is set',
    authBoundary: 'No app telemetry (Application Insights was removed); console and system logs only',
    keyConfig: ['infra/monitoring.bicep', 'Per app: restarts > 3, 5xx, no replicas (prod only)', 'PostgreSQL: CPU, storage, failed connections', 'Warning at 80% of the daily cap'],
    cliCommand: 'az monitor metrics alert list -g rg-samsync-orbit-dev-eu -o table',
    summary: 'Every app and job logs here, as do blob file access and PostgreSQL server logs. Startup, liveness and readiness probes are set per app in main.bicep; the .NET apps and ORBIT use /health/live (no database) and /health/ready (checks the database).',
  },
};

export interface AppLinkRow {
  from: string;
  to: string;
  how: string;
}

export const APP_LINKS: AppLinkRow[] = [
  { from: 'Browser', to: 'ca-samsync-site, ca-orbit-site, ca-admin', how: 'HTTPS. The two sites are nginx and pass /api to their internal API (API_UPSTREAM_URL). Signed session cookie; Sync and Admin changes also need the X-Requested-With header.' },
  { from: 'Sync browser app', to: 'ca-samsync-api', how: 'GET /api/data-versions every 2 minutes and when the tab comes back; only lists whose write counter moved are fetched again (with ETags). Full check every 10 minutes.' },
  { from: 'ca-samsync-api', to: 'PostgreSQL', how: 'Lists come from an in-memory cache per data mode, read again when the PostgreSQL write counters (pg_stat_user_tables) move or after 5 minutes. A write through a replica clears that replica at once.' },
  { from: 'ca-samsync-api, ca-admin, ca-auto-engine', to: 'platform.app_events', how: 'Case, note, HOT and document sign-off changes write an event row in the same transaction. The engine claims pending events every 15 seconds and runs matching event rules.' },
  { from: 'ca-admin', to: 'ca-auto-engine', how: 'X-Internal-Key: connection tests, Poll now and Poll all now (queued in platform.dataset_poll_runs and worked by a ca-admin background worker), rule test runs and Run now, OAuth exchange.' },
  { from: 'ca-samsync-api, ca-auto-engine', to: 'ca-notify-engine', how: 'Write platform.outbox_events, then wake the engine (X-Internal-Key); it sends in-app notifications, email and chat alerts.' },
  { from: 'ca-samsync-api, ca-admin', to: 'ca-notify-engine', how: 'Account emails: POST /api/account-email (X-Internal-Key) sends one link or access decision through the Email connection and saves nothing.' },
  { from: 'ca-samsync-api, ca-admin', to: 'ca-pdf-renderer', how: 'Document HTML to PDF (PDF_RENDERER_URL).' },
  { from: 'ca-samsync-api, ca-admin', to: 'Blob storage', how: 'Managed identity (Storage Blob Data Contributor) through STORAGE_ACCOUNT_URL.' },
  { from: 'job-connector-poller', to: 'ca-auto-engine', how: 'Every 5 minutes: POST /api/connectors/poll-due, then /api/connectors/outbound/process (X-Internal-Key).' },
  { from: 'job-flexera-cases', to: 'ca-auto-engine', how: 'POST /api/flexera-job/cases with what the headless browser read (X-Job-Key).' },
  { from: 'ca-auto-engine', to: 'Outside systems', how: 'Polls through OutboundUrlValidator with rate limit and circuit breaker; email and outgoing webhooks from rules; Azure OpenAI for case summaries. ServiceNow outbound jobs end as NotSent.' },
  { from: 'ORBIT', to: 'Sync', how: 'Only through the database: ORBIT reads shared customers, contacts and cases and saves its score in orbit.*; Sync reads it from orbit.account_indicators by customer id. ORBIT case requests go through platform.record_orbit_servicenow_request onto the not sent list; Sync health check requests use the same rules.' },
  { from: 'Sync Service Monitor (on a server)', to: 'ca-samsync-site, then ca-samsync-api', how: 'Outbound HTTPS with its own sign-in bound to one server: heartbeats, and checks for a signed update and pushed settings.' },
  { from: 'ca-admin', to: 'GitHub releases, Blob storage', how: 'Reads the latest Service Monitor release from a fixed address, verifies its signature and stores the installer in monitor-releases.' },
  { from: 'ca-admin', to: 'Container Apps jobs', how: 'Run now on Scheduled jobs starts a job and reads its runs, with a custom role that allows nothing else.' },
  { from: 'Every app and job', to: 'Log Analytics', how: 'Console and system logs through the Container Apps environment. No app telemetry.' },
];

export const CONTAINER_INVENTORY: ContainerInventoryRow[] = [
  {
    service: 'Admin console (UI + API)',
    resourceName: 'ca-admin-{env}',
    ingress: 'External :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-admin',
    identity: 'mi-admin-api-{env}',
    devScale: 'min 0 / max 1, warm 07:00-19:00 weekdays',
    enterpriseScale: 'min 1 / max 2',
  },
  {
    service: 'Sync Web Proxy',
    resourceName: 'ca-samsync-site-{env}',
    ingress: 'External :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-site',
    identity: 'None',
    devScale: 'min 0 / max 1, warm 07:00-19:00 weekdays',
    enterpriseScale: 'min 1 / max 3',
  },
  {
    service: 'Sync Backend API',
    resourceName: 'ca-samsync-api-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-api',
    identity: 'mi-samsync-api-{env}',
    devScale: 'min 1 / max 1 (always warm), 0.5 vCPU / 1 GiB',
    enterpriseScale: 'min 1 / max 3',
  },
  {
    service: 'ORBIT Web Proxy',
    resourceName: 'ca-orbit-site-{env}',
    ingress: 'External :8080',
    imageRepo: 'ghcr.io/owxn-r6/orbit-site',
    identity: 'None',
    devScale: 'min 0 / max 1, warm 07:00-19:00 weekdays',
    enterpriseScale: 'min 1 / max 3',
  },
  {
    service: 'ORBIT Backend API',
    resourceName: 'ca-orbit-api-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/orbit-api',
    identity: 'mi-orbit-api-{env}',
    devScale: 'min 0 / max 1, warm 07:00-19:00 weekdays',
    enterpriseScale: 'min 1 / max 1',
  },
  {
    service: 'Automation & Connectors',
    resourceName: 'ca-auto-engine-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-automation',
    identity: 'mi-auto-engine-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 1',
  },
  {
    service: 'Notification Engine',
    resourceName: 'ca-notify-engine-{env}',
    ingress: 'Internal :8080',
    imageRepo: 'ghcr.io/owxn-r6/samsync-notifications',
    identity: 'mi-notify-engine-{env}',
    devScale: 'min 0 / max 1',
    enterpriseScale: 'min 1 / max 1',
  },
  {
    service: 'PDF Renderer (Gotenberg)',
    resourceName: 'ca-pdf-renderer-{env}',
    ingress: 'Internal :3000',
    imageRepo: 'docker.io/gotenberg/gotenberg:8.15.2',
    identity: 'None (internal only)',
    devScale: 'min 0 / max 2',
    enterpriseScale: 'min 1 / max 3',
  },
  {
    service: 'Connector Poller Cron Job',
    resourceName: 'job-connector-poller-{env}',
    ingress: 'None (Cron */5 * * * *)',
    imageRepo: 'quay.io/curl/curl:8.11.1',
    identity: 'X-Internal-Key secret',
    devScale: 'Scheduled job',
    enterpriseScale: 'Scheduled job',
  },
  {
    service: 'Flexera Community Cases Job',
    resourceName: 'job-flexera-cases-{env}',
    ingress: 'None (Cron */30 * * * *)',
    imageRepo: 'ghcr.io/owxn-r6/samsync-flexera-cases',
    identity: 'X-Internal-Key + Flexera Community connection sign-in',
    devScale: 'Scheduled job',
    enterpriseScale: 'Scheduled job',
  },
  {
    service: 'Log Analytics + alerts',
    resourceName: 'log-samsyncorbit-{env}',
    ingress: 'None',
    imageRepo: 'Workspace PerGB2018, 30 days; infra/monitoring.bicep',
    identity: 'Action group only when alertEmail is set',
    devScale: 'Daily cap 0.3 GB',
    enterpriseScale: 'Daily cap 5 GB',
  },
  {
    service: 'Blob Storage',
    resourceName: '<prefix><env><suffix>',
    ingress: 'HTTPS only',
    imageRepo: 'Standard_LRS: samsync-docs, samsync-imports, orbit-attachments, generated-files, monitor-releases',
    identity: 'Blob Data Contributor: samsync-api, orbit-api, admin',
    devScale: 'Standard_LRS',
    enterpriseScale: 'Standard_LRS',
  },
  {
    service: 'Azure OpenAI (AI case summaries)',
    resourceName: 'oai-samsyncorbit-{env}-<suffix>',
    ingress: 'Azure endpoint, keys disabled (Entra ID only)',
    imageRepo: 'Deployment gpt-4o (2024-11-20), Standard',
    identity: 'mi-auto-engine-{env} (Cognitive Services OpenAI User)',
    devScale: 'Sweden Central, capacity 10; created by infra/add-ai-summaries-dev.ps1, not main.bicep',
    enterpriseScale: 'Planned: UK region, needs production sign-off',
  },
];

export const DEV_VS_ENTERPRISE: DevEnterpriseRow[] = [
  {
    capability: 'Connector Credential Vault',
    devFree: 'EncryptedPostgresConnectorSecretStore (AES-256-GCM + CONNECTOR_ENCRYPTION_KEY)',
    enterprise: 'Same today (enableKeyVault = false). KeyVaultConnectorSecretStore when enableKeyVault is true',
    notes: 'Chosen automatically when KEY_VAULT_URL is set.',
  },
  {
    capability: 'Scheduled polling',
    devFree: 'job-connector-poller-dev wakes ca-auto-engine-dev every 5 minutes (minReplicas 0)',
    enterprise: 'The same job; apps run with minReplicas 1',
    notes: 'There is no in-process poller: polling only runs when the job (or an admin) calls the engine.',
  },
  {
    capability: 'Keep warm',
    devFree: 'Apps people open stay at 1 replica 07:00-19:00 on weekdays (UK); the Sync API keeps 1 all the time; engines scale to zero',
    enterprise: 'Off (minReplicas 1)',
    notes: 'keepWarmDuringWorkHours; KEEP IN STEP with infra/set-work-hours-dev.ps1.',
  },
  {
    capability: 'Live / demo data',
    devFree: 'Admin Settings switch (shared.app_settings data_mode) between samsync_orbit_dev and samsync_orbit_demo. Demo by default; live needs the unlock password (pending release)',
    enterprise: 'Planned: live only; the demo database is a development aid',
    notes: 'Only customer data is split. Reference data is read from and saved to live. db scripts must be applied to both databases (apply-db.ps1 -Demo).',
  },
  {
    capability: 'AI case summaries & categories',
    devFree: 'Open ServiceNow cases of mapped customers; mode off / manual / automatic and a daily limit on Admin Settings; GBP 10 budget alert',
    enterprise: 'Not enabled: needs privacy, security and cost sign-off (issue #141)',
    notes: 'Case notes are read from ServiceNow only when summarising and are never stored or logged; only the latest summary is kept.',
  },
  {
    capability: 'Scaling',
    devFree: 'At most 1 replica per app (the PDF renderer 2); HTTP scale rule',
    enterprise: 'Sync API and both sites up to 3 replicas, admin console 2; HTTP and 70% CPU rules',
    notes: 'maxReplicas, httpConcurrentRequests and cpuScalePercent in main.bicep. ORBIT API and engines stay at 1.',
  },
  {
    capability: 'PostgreSQL',
    devFree: 'Standard_B1ms (Burstable), 32 GB, 7-day backups, max 50 connections',
    enterprise: 'Standard_D2ds_v4 (General Purpose), 128 GB',
    notes: 'No high availability or geo-redundant backup in either.',
  },
  {
    capability: 'Logs',
    devFree: 'Daily cap 0.3 GB',
    enterprise: 'Daily cap 5 GB',
    notes: 'Warning alert at 80% of the cap.',
  },
  {
    capability: 'Azure Resource Group & Region',
    devFree: 'rg-samsync-orbit-dev-eu (North Europe)',
    enterprise: 'North Europe (prod.bicepparam); a separate resource group',
    notes: 'No VNet or private endpoints in Bicep yet.',
  },
  {
    capability: 'Network & IP Allowlisting',
    devFree: 'Public ingress; allowedClientIp / adminAllowedClientIp left empty, so no IP restriction',
    enterprise: 'Owner decision: IP restrictions come with production',
    notes: 'RFC1918 connector hosts allowlisted via CONNECTOR_ALLOWED_PRIVATE_HOSTS.',
  },
];

export const DB_SCHEMAS: DbSchemaInfo[] = [
  {
    schema: 'shared',
    objectCount: '37 tables + 2 views',
    ownerPurpose: 'Data every app uses: customers, contacts, cases, renewals, products, users, documents and templates, connections and their staging records, licence positions, survey responses, settings and the audit log. ORBIT reads customers, contacts and cases from here and keeps no copy of its own.',
    roleGrants: 'role_admin_api (RW config/users/connections), role_samsync_api & role_orbit_api (app writes + RO staging), role_auto_engine (upsert canonical, including Snow Atlas products and renewals)',
    keyTables: [
      'shared.users',
      'shared.accounts',
      'shared.account_identifiers',
      'shared.contacts',
      'shared.cases',
      'shared.vendor_case_links',
      'shared.account_managers',
      'shared.password_links',
      'shared.account_renewals',
      'shared.licence_positions',
      'shared.contact_survey_responses',
      'shared.products',
      'shared.timeline_notes',
      'shared.document_templates',
      'shared.document_snapshots',
      'shared.platform_connections',
      'shared.connection_datasets',
      'shared.connector_records',
      'shared.vendor_release_notes',
      'shared.app_settings',
      'shared.api_clients',
      'shared.audit_log',
      'shared.page_overrides',
      'shared.custom_pages',
    ],
    boundaryRule: 'References only shared.*; acts as the single correlation bridge between samsync.* and orbit.*.',
  },
  {
    schema: 'samsync',
    objectCount: '37 tables + 4 views',
    ownerPurpose: 'Sync only: customer profiles, activities, account plans, savings and contract hours, consultancy projects, tasks and time, SOW history, documents, calendar, HOT history, problem records, vendor audits, lookups, servers and the server monitor.',
    roleGrants: 'role_samsync_api (RW), role_auto_engine (master_servers & server_accounts upsert; account_profiles device count; problem suggestions), role_admin_api (governance). samsync.sow_lines can only be added to: role_samsync_api reads and adds, role_orbit_api and role_bi_ro read, and a trigger refuses any change or delete',
    keyTables: [
      'samsync.account_profiles',
      'samsync.account_activities',
      'samsync.consultancy_projects',
      'samsync.consultancy_tasks',
      'samsync.sow_lines',
      'samsync.time_entries',
      'samsync.contract_hours',
      'samsync.account_plans',
      'samsync.account_savings',
      'samsync.vendor_audits',
      'samsync.documents',
      'samsync.calendar_events',
      'samsync.calendar_schedule_rules',
      'samsync.hot_customer_periods',
      'samsync.problems',
      'samsync.problem_cases',
      'samsync.problem_suggestions',
      'samsync.case_vectors',
      'samsync.lookup_catalog',
      'samsync.master_servers',
      'samsync.server_accounts',
      'samsync.server_performance_logs',
      'samsync.monitor_servers',
      'samsync.monitor_releases',
    ],
    boundaryRule: 'Zero foreign keys pointing to orbit.*; joins only through shared.accounts or shared.users.',
  },
  {
    schema: 'orbit',
    objectCount: '6 tables + 2 views',
    ownerPurpose: 'What ORBIT owns, keyed by shared.accounts.id: connector readings (platform checks, signals), its daily health reading and score, per-customer settings and targets, SAM Intelligence months and its configuration. Sync reads the score through orbit.account_indicators and never works out its own.',
    roleGrants: 'role_orbit_api (RW), role_auto_engine (checks/signals/metrics upsert), role_samsync_api (reads the views)',
    keyTables: [
      'orbit.platform_checks',
      'orbit.signals',
      'orbit.account_metrics_daily',
      'orbit.account_settings',
      'orbit.intel_service',
      'orbit.configurations',
      'orbit.account_indicators (view)',
      'orbit.account_score_history (view)',
    ],
    boundaryRule: 'Zero foreign keys pointing to samsync.*; never persists live Microsoft Graph mail or Teams payloads.',
  },
  {
    schema: 'platform',
    objectCount: '19 tables',
    ownerPurpose: 'Internals: encrypted connector secrets, test history, the outbound (not sent) queue, automation rules and runs, app events, the notification outbox, shared connector rate limits, Poll all now runs, bulk import batches, generated files, scheduled job state, the live data lock and ServiceNow settings.',
    roleGrants: 'platform.connection_secrets strictly restricted to role_admin_api + role_auto_engine (REVOKED from all other roles & PUBLIC)',
    keyTables: [
      'platform.connection_secrets',
      'platform.connector_test_logs',
      'platform.sync_watermarks',
      'platform.connector_rate_windows',
      'platform.outbound_sync_jobs',
      'platform.automation_rules',
      'platform.automation_job_runs',
      'platform.automation_inbound_secrets',
      'platform.app_events',
      'platform.outbox_events',
      'platform.notifications',
      'platform.bulk_import_batches',
      'platform.dataset_poll_runs',
      'platform.dataset_poll_run_items',
      'platform.servicenow_code_mappings',
      'platform.servicenow_auto_raise',
      'platform.live_lock',
      'platform.scheduled_job_state',
      'platform.generated_files',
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
    canonicalTargets: 'shared.cases (outbound changes are listed, not sent)',
    keyMapping: 'sys_id -> servicenow_case_id; number -> case_number; priority -> priority; state -> state; active -> is_active; short_description; description; close_notes; contact_type and opened_by help set raised_via',
    upsertKey: 'servicenow_case_id / case_number',
  },
  {
    platformType: 'SnowAtlas',
    datasetKey: 'technical_health',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.account_identifiers, orbit.platform_checks, orbit.account_metrics_daily, samsync.account_profiles, shared.licence_positions, account_products and account_renewals',
    keyMapping: 'tenant -> snow_atlas_tenant_id; whole reading (computers, Extenders, connectors, agent versions) -> detail_json; raw counts -> summary_json; old90 -> stale_device_count; status Unknown; total active devices -> device_count unless typed by hand; licences -> account products and renewals (real tenants only with SNOW_ATLAS_LICENCES_ENABLED=true). Not scored here: ORBIT works out the health score from it',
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
    datasetKey: 'technical_health',
    direction: 'Inbound',
    stagingTable: 'shared.connector_records',
    canonicalTargets: 'shared.account_identifiers, orbit.platform_checks, orbit.account_metrics_daily, samsync.account_profiles, shared.licence_positions, account_products and account_renewals',
    keyMapping: 'customerId -> snow_slm_customer_id; whole SLM reading (active/quarantined devices, scan windows, OS families, agent versions, users/apps/licences counts) -> detail_json; old90 -> stale_device_count; quarantined -> quarantine_count; status Unknown; total -> device_count unless typed by hand; licences -> account products when readLicences is enabled',
    upsertKey: '(account_id, checked_at, SnowSLM)',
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

export const RUNBOOK_COMMANDS: RunbookItem[] = [
  {
    id: 'health-status',
    category: 'Health & Inventory',
    title: 'Check All Dev Container Apps & Live Health Endpoints',
    description: 'Inspect running replicas, deployed image digests/tags, and live PostgreSQL health across Admin, Sync, and ORBIT.',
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
    description: 'infra/deploy.ps1 does the release in order for dev, test or prod: checks the images exist, previews, dry-runs the database on live and demo, runs new scripts, pins every app and job to the commit, runs smoke checks and prints the rollback command. It changes nothing without -Apply, and never generates or changes a secret. Add -Infrastructure to apply main.bicep as well: read the what-if first.',
    language: 'PowerShell 5.1',
    code: `$tag = "sha-<commit>"
# Preview
.\\infra\\deploy.ps1 -Environment dev -ImageTag $tag
# Release
.\\infra\\deploy.ps1 -Environment dev -ImageTag $tag -ApplyDatabase -Apply
# Preview Bicep changes as well
.\\infra\\deploy.ps1 -Environment dev -ImageTag $tag -Infrastructure
# The first -Infrastructure -Apply after #399 also needs -AllowRemove (it removes the n8n and unused settings)`,
  },
  {
    id: 'probes-alerts',
    category: 'Health & Inventory',
    title: 'Health Probes and Alerts',
    description: 'Every app has startup, liveness and readiness probes in main.bicep. The .NET apps and ORBIT answer /health/live without touching the database, so an outage does not restart them, and /health/ready checks the database. Azure alerts (restarts, 5xx, PostgreSQL CPU, storage and failed connections, and a warning at 80% of the daily log cap) come from infra/monitoring.bicep, which main.bicep includes, so deploy.ps1 -Infrastructure applies them. They are emailed only when alertEmail is set. The notification engine sends app alerts, including connector circuit-open, to the Chat alerts connection.',
    language: 'PowerShell 5.1',
    code: `$rg = "rg-samsync-orbit-dev-eu"
az monitor metrics alert list -g $rg --query "[].{Name:name, Enabled:enabled, Severity:severity}" -o table
az monitor scheduled-query list -g $rg --query "[].name" -o tsv

az containerapp revision list -g $rg -n ca-samsync-api-dev --query "[].{Revision:name, Active:properties.active, Health:properties.healthState}" -o table
az containerapp logs show -g $rg -n ca-notify-engine-dev --tail 60 --type console`,
  },
  {
    id: 'logs-tail',
    category: 'Logs & Troubleshooting',
    title: 'Stream Recent Console Logs per Container App',
    description: 'View the latest console logs for Admin console, Automation Connector Worker, or API backends.',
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
    title: 'Publish :sha-<short> Images from main',
    description: 'Images are published on a schedule from main. To deploy sooner, run the publish workflows on main, then release with deploy.ps1. Prerequisites: gh signed in with permission to run workflows. Rollback: see "Roll Container Apps Back".',
    language: 'PowerShell 5.1',
    code: `git fetch origin
$sha = (git rev-parse --short origin/main).Trim()
gh workflow run build-containers.yml --ref main
gh run watch (gh run list --workflow build-containers.yml --limit 1 --json databaseId -q ".[0].databaseId")

# ORBIT images come from orbit-build.yml (run it the same way).
# Then release with infra\\deploy.ps1 (see Release Order above).`,
  },
  {
    id: 'rotate-secret',
    category: 'Secret Management',
    title: 'Replace CONNECTOR_ENCRYPTION_KEY (Without Echoing)',
    description: 'This creates a NEW key: every saved connection credential must be re-entered afterwards. The admin console and both engines must get the same value: follow docs/runbooks/key-rotation.md, which covers them all.',
    language: 'PowerShell 5.1',
    code: `# Follow docs/runbooks/key-rotation.md`,
  },
  {
    id: 'rollback',
    category: 'Rollback',
    title: 'Roll Container Apps Back to an Earlier Commit',
    description: 'Deploy the earlier commit again: deploy.ps1 prints this command before it changes anything. It moves every app and job. Database changes are not undone.',
    language: 'PowerShell 5.1',
    code: `.\\infra\\deploy.ps1 -Environment dev -ImageTag sha-<last-good-commit> -SkipDatabase -Apply`,
  },
];

export const REPO_MODULES: RepoModuleRow[] = [
  { path: 'backend/SamSyncOrbit.SharedData/', stack: '.NET 11 EF Core', responsibility: 'Shared entities, PlatformDbContext (writes platform.app_events in the same save), OrbitDbContext, data modes, pool caps (UseSharedPostgres), IOutboundSyncDispatcher.' },
  { path: 'backend/SamSyncOrbit.Auth/', stack: '.NET 11 Library', responsibility: 'Roles, session cookie, X-Internal-Key check, CSRF header middleware, Bulk data permission.' },
  { path: 'backend/SamSyncOrbit.Connectors/', stack: '.NET 11 Library', responsibility: 'IConnectorSecretStore (AES-GCM & Key Vault), OutboundUrlValidator (SSRF), ConnectorDatasetCatalog, adapters.' },
  { path: 'backend/SamSyncOrbit.Documents/ & SamSyncOrbit.SnowAtlas/', stack: '.NET 11 Library', responsibility: 'Document generation (Gotenberg PDF) and the Snow Atlas reading.' },
  { path: 'backend/SamSync.Automation/', stack: '.NET 11 Worker/API', responsibility: 'Connector tester, poller and outbound processor, ConnectorUpsertPipeline, automation rules and app event dispatch, digest, escalations, AI case summaries.' },
  { path: 'backend/SamSync.FlexeraCases/', stack: '.NET 11 + headless browser', responsibility: 'Flexera Community cases job; results go to the engine.' },
  { path: 'backend/Admin.Api/', stack: '.NET 11 Web API', responsibility: 'Admin console backend: cookie auth, impersonation, connections, rule builder, Import, database explorer, Poll all now worker, Document Studio seeding, engine proxy.' },
  { path: 'backend/SamSync.Api/', stack: '.NET 11 Web API', responsibility: 'Sync domain API, data versions and list cache, mass update, read-only GET /api/connector-data (Admins only), ServiceNow not-sent records. Its image builds from the repository root to include orbit/src/Orbit.Core/CaseRaising.cs.' },
  { path: 'backend/SamSync.Notifications/', stack: '.NET 11 Worker', responsibility: 'Outbox notification dispatcher: in-app, email and chat alerts.' },
  { path: 'orbit/ (Orbit.Core, Orbit.Web, Orbit.Desktop)', stack: '.NET 11 + static pages', responsibility: 'ORBIT engine and health score, web host with its pages, desktop app. Built by orbit/build.ps1.' },
  { path: 'admin-frontend/', stack: 'React 19 + Vite 8 + TS', responsibility: 'Admin console UI compiled into Admin.Api/wwwroot.' },
  { path: 'frontend/ & orbit-frontend/', stack: 'React + Vite / nginx', responsibility: 'Sync workspace UI; orbit-frontend is only the nginx proxy in front of ca-orbit-api.' },
  { path: 'backend/Sync.ServiceMonitor*', stack: '.NET 11 Windows service + MSI', responsibility: 'Server monitor, its configurator and installer. Built, tested and published by service-monitor-msi.yml.' },
  { path: 'tests/e2e/', stack: 'Browser tests', responsibility: 'Smoke tests for Sync and the Admin console (e2e.yml).' },
  { path: 'db/NNN_*.sql + apply-db.ps1', stack: 'PostgreSQL 16 DDL', responsibility: 'Numbered idempotent scripts, found automatically by apply-db.ps1 and this page, and CONNECTOR_TABLE_MAPPING.md.' },
  { path: 'infra/main.bicep + monitoring.bicep + env/*.bicepparam', stack: 'Azure Bicep', responsibility: 'Container Apps environment, apps and jobs, PostgreSQL, storage, Log Analytics and alerts, managed identities, optional Key Vault. Released by infra/deploy.ps1.' },
];

export const LOCAL_VERIFY_SCRIPT = `git branch --show-current
./scripts/test-env.ps1   # throwaway PostgreSQL + browser for the tests that need them; without it they fail (docs/testing.md)
dotnet build SamSync.sln -c Release --nologo
dotnet test SamSync.sln -c Release --no-build --logger "console;verbosity=minimal"
Push-Location admin-frontend; npm.cmd ci; npm.cmd run lint; npm.cmd test; npm.cmd run build; Pop-Location
Push-Location frontend; npm.cmd ci; npm.cmd run lint; npm.cmd test; npm.cmd run build; Pop-Location
.\\orbit\\build.ps1
# Placeholders only (as samsync-ci.yml): enough to compile the parameter files
foreach ($n in 'POSTGRES_ADMIN_PASSWORD', 'INTERNAL_SERVICE_KEY', 'AUTH_SIGNING_KEY', 'CONNECTOR_ENCRYPTION_KEY') { Set-Item "env:$n" 'local-placeholder' }
$env:IMAGE_TAG = 'sha-0000000'
az bicep lint --file infra/main.bicep
az bicep build --file infra/main.bicep --stdout | Out-Null
foreach ($f in 'dev', 'test', 'prod') { az bicep build-params --file "infra/env/$f.bicepparam" --stdout | Out-Null }
powershell -NoProfile -File infra/test-deploy.ps1`;
