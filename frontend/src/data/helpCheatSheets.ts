export interface HelpLink {
  label: string;
  to: string;
}

export interface HelpCheatSheet {
  id: string;
  title: string;
  summary: string;
  keywords: string[];
  steps: string[];
  links: HelpLink[];
}

export const HELP_CHEAT_SHEETS: HelpCheatSheet[] = [
  {
    id: 'accounts-plans',
    title: 'Customers & Account Plans',
    summary: 'Manage customer CRM records, contacts, account plans, and QBR review cadence.',
    keywords: ['accounts', 'crm', 'contacts', 'account plan', 'qbr', 'orbit', 'itxm', 'stakeholders'],
    steps: [
      'Open Customers to filter customers by platform, hosted location, or HOT status, or create a new customer record.',
      'Open a customer to update contacts, mark healthcheck recipients, and jump straight to the customer in ORBIT.',
      'Use the Account plan section to record goals, objectives, risks, opportunities, and key stakeholders with owners and review dates.',
    ],
    links: [{ label: 'Open Customers', to: '/accounts' }],
  },
  {
    id: 'renewals-forecasting',
    title: 'Renewals & Forecasting',
    summary: 'Track contract end dates, renewal exposure, and missing data before it skews forecasts.',
    keywords: ['renewals', 'forecast', 'exposure', 'expiry', 'contracts', 'data quality', 'entitlements'],
    steps: [
      'Keep product entitlements, license counts, and start/end dates up to date on each customer record.',
      'Run Data quality checks to spot missing renewal dates, unmapped customers, or gaps that distort early warnings.',
      'Review upcoming renewal windows and savings on the Reporting renewals tab.',
    ],
    links: [
      { label: 'Customers', to: '/accounts' },
      { label: 'Data quality', to: '/data-quality' },
    ],
  },
  {
    id: 'consultancy-sows',
    title: 'Consultancy Projects & SOWs',
    summary: 'Coordinate chargeable delivery engagements, OREF links, SOW lines, and tasks.',
    keywords: ['consultancy', 'projects', 'sow', 'statement of work', 'oref', 'tasks', 'hours', 'invoiced'],
    steps: [
      'Track engagements in Consultancy and link chargeable work to an Order Reference (OREF) and customer.',
      'Open a project to manage its SOW, compare the time planned with the time taken, and update invoicing status. The list flags a project that may run out of time or needs a new consultant or CJT.',
      'Use Consultancy Tasks and the My work filter to manage assigned delivery actions.',
    ],
    links: [
      { label: 'Consultancy', to: '/consultancy' },
      { label: 'Consultancy Tasks', to: '/tasks' },
    ],
  },
  {
    id: 'documents-healthchecks',
    title: 'Documents & Healthchecks',
    summary: 'Create, preview, and export Classic Snow and Atlas Healthchecks and Buildsheets.',
    keywords: ['documents', 'healthcheck', 'buildsheet', 'smacc', 'atlas', 'snow', 'templates', 'export'],
    steps: [
      'Start from Documents and pick a template (Classic Snow Healthcheck, Classic Snow BuildSheet, Atlas Healthcheck, or Atlas Buildsheet).',
      'Toggle modular SMACC & Atlas sections as needed: Sign-Off, Snow Servers, Connectors, Agents, Currency, and Recommendations.',
      'Check the live preview and lock or export the completed document for handover.',
    ],
    links: [{ label: 'Open Documents', to: '/documents' }],
  },
  {
    id: 'cases-hot-escalations',
    title: 'Cases & HOT Escalations',
    summary: 'Triage support cases, elevate HOT customers, and group recurring incidents into problems.',
    keywords: ['cases', 'support', 'tickets', 'hot', 'escalations', 'problems', 'servicenow', 'triage'],
    steps: [
      'Triage open cases in Cases, or press Ctrl + K to search across both active and closed cases.',
      'Flag a customer as a HOT Customer during an active operational escalation so it surfaces in HOT Customers and Home triage.',
      'Link systemic or repeated customer issues under Problems to track root-cause resolution.',
    ],
    links: [
      { label: 'Cases', to: '/cases' },
      { label: 'HOT Customers', to: '/hot' },
      { label: 'Problems', to: '/problems' },
    ],
  },
  {
    id: 'reporting-saved-views',
    title: 'Reporting & Saved Views',
    summary: 'Inspect renewal exposure, case analytics, and escalations with reusable filtered views.',
    keywords: ['reporting', 'reports', 'saved views', 'csv', 'export', 'analytics', 'filters'],
    steps: [
      'Open Reporting and switch between Renewals, Case Analytics, and Escalations (based on your role permissions).',
      'Sort or filter table columns, then store your layout with Saved Views for one-click reuse.',
      'Export filtered renewal rows to CSV when sharing snapshots outside Sync.',
    ],
    links: [{ label: 'Open Reporting', to: '/reporting' }],
  },
  {
    id: 'quarterly-report',
    title: 'The quarterly report',
    summary: 'The quarter at a glance for CJT, Leads and Admins: customers, services and teams.',
    keywords: ['quarterly', 'quarter', 'management', 'joined', 'left', 'churn', 'services', 'consultancy', 'free work', 'workload', 'pdf'],
    steps: [
      'Open Reporting, then Quarterly. Quarters follow the Softcat financial year, which starts on 1 August.',
      'Joined and left come from contract dates. A customer has left (churn) when a contract ends and nothing covers or follows it within 30 days.',
      'Press any number to see the records behind it, or "See the detail" for a section\'s table and CSV export.',
      'Use "Choose sections" to show more or less (Room to grow and Workload start switched off), and PDF to share the result.',
    ],
    links: [{ label: 'Open the quarterly report', to: '/reporting' }],
  },
  {
    id: 'mailing-lists-calendar',
    title: 'Mailing Lists & Calendar',
    summary: 'Prepare compliant BCC recipient lists and coordinate customer delivery schedules.',
    keywords: ['mailing list', 'bcc', 'contacts', 'email', 'calendar', 'schedule', 'preplanning'],
    steps: [
      'Use Mailing list to preview eligible contacts, check why any were excluded, and copy a BCC list for your mail client (Sync never sends emails directly).',
      'Check Calendar for upcoming customer engagements, renewals, and team availability.',
    ],
    links: [
      { label: 'Mailing list', to: '/mailing-list' },
      { label: 'Calendar', to: '/calendar' },
    ],
  },
  {
    id: 'shortcuts-terminology',
    title: 'Keyboard Shortcuts & Terminology',
    summary: 'Core Sync keyboard shortcuts, role scopes, and Softcat SAM terms.',
    keywords: ['shortcuts', 'keyboard', 'ctrl+k', 'ctrl+s', 'ctrl+enter', 'esc', 'terminology', 'glossary', 'hot', 'oref', 'itxm', 'smacc', 'atlas', 'roles'],
    steps: [
      'Ctrl + K opens Quick jump (Customers, Projects, Documents, Cases, Pages); Ctrl + S saves a detail workspace; Ctrl + Enter posts a note; Esc closes modals and drawers.',
      'HOT Customer: High-priority operational escalation flag pinning the customer to the Home triage queue and escalation view.',
      'OREF (Order Reference): Softcat commercial order reference linking chargeable consultancy projects and customer product entitlements.',
      'ITXM Specialist: IT Experience Management specialist aligned with the customer\'s ServiceNow and SAM delivery team.',
      'SMACC & Atlas Modules: Modular Healthcheck & Buildsheet sections toggled per document.',
      'Roles: Sync enforces permissions across Admin, Lead, Consultant, Support, CJT (financials), and ReadOnly.',
    ],
    links: [{ label: 'Home', to: '/' }],
  },
];
