const prefetchedKeys = new Set<string>();

function runPrefetch(key: string, loader: () => Promise<unknown>): void {
  if (prefetchedKeys.has(key)) return;
  prefetchedKeys.add(key);
  void loader().catch(() => {
    prefetchedKeys.delete(key);
  });
}

export const loadAuthenticatedApp = () => import('./AuthenticatedApp');
export const loadHomePage = () => import('./pages/HomePage');
export const loadAccountsPage = () => import('./pages/AccountsPage');
export const loadAccountDetailPage = () => import('./pages/AccountDetailPage');
export const loadConsultancyPage = () => import('./pages/ConsultancyPage');
export const loadConsultancyDetailPage = () => import('./pages/ConsultancyDetailPage');
export const loadTasksPage = () => import('./pages/TasksPage');
export const loadDocumentsPage = () => import('./pages/DocumentsPage');
export const loadDocumentDetailPage = () => import('./pages/DocumentDetailPage');
export const loadReportingPage = () => import('./pages/ReportingPage');
export const loadCasesPage = () => import('./pages/CasesPage');
export const loadHotCustomersPage = () => import('./pages/HotCustomersPage');
export const loadCaseDetailPage = () => import('./pages/CaseDetailPage');
export const loadServiceNowMappingPage = () => import('./pages/ServiceNowMappingPage');
export const loadCalendarPage = () => import('./pages/CalendarPage');
export const loadCalendarAdminPage = () => import('./pages/CalendarAdminPage');
export const loadDataQualityPage = () => import('./pages/DataQualityPage');
export const loadCustomPageView = () => import('./pages/CustomPageView');
export const loadProductReleasesPage = () => import('./pages/ProductReleasesPage');
export const loadProblemsPage = () => import('./pages/ProblemsPage');
export const loadMailingListPage = () => import('./pages/MailingListPage');
export const loadHelpPage = () => import('./pages/HelpPage');
export const loadEstateHealthPage = () => import('./pages/EstateHealthPage');

const ROUTE_LOADERS: { prefix: string; exact?: boolean; loader: () => Promise<unknown> }[] = [
  { prefix: '/', exact: true, loader: loadHomePage },
  // One customer, project, document or case, before the list it's in
  { prefix: '/accounts/', loader: loadAccountDetailPage },
  { prefix: '/consultancy/', loader: loadConsultancyDetailPage },
  { prefix: '/documents/', loader: loadDocumentDetailPage },
  { prefix: '/cases/', loader: loadCaseDetailPage },
  { prefix: '/accounts', loader: loadAccountsPage },
  { prefix: '/consultancy', loader: loadConsultancyPage },
  { prefix: '/tasks', loader: loadTasksPage },
  { prefix: '/documents', loader: loadDocumentsPage },
  { prefix: '/reporting', loader: loadReportingPage },
  { prefix: '/cases', loader: loadCasesPage },
  { prefix: '/hot', loader: loadHotCustomersPage },
  { prefix: '/mappings', loader: loadServiceNowMappingPage },
  { prefix: '/data-quality', loader: loadDataQualityPage },
  { prefix: '/calendar-admin', loader: loadCalendarAdminPage },
  { prefix: '/calendar', loader: loadCalendarPage },
  { prefix: '/custom/', loader: loadCustomPageView },
  { prefix: '/releases', loader: loadProductReleasesPage },
  { prefix: '/problems', loader: loadProblemsPage },
  { prefix: '/mailing-list', loader: loadMailingListPage },
  { prefix: '/estate-health', loader: loadEstateHealthPage },
  { prefix: '/help', loader: loadHelpPage },
];

/** Preloads the chunk for a link on hover or focus so navigation feels instant. */
export function prefetchRoute(path: string): void {
  const match = ROUTE_LOADERS.find((entry) =>
    entry.exact ? path === entry.prefix : path.startsWith(entry.prefix)
  );
  if (!match) return;
  runPrefetch(`route:${match.prefix}`, match.loader);
}

/** Preloads the authenticated workspace shell and landing route while credentials verify. */
export function prefetchAuthenticatedWorkspace(): void {
  runPrefetch('app:authenticated', loadAuthenticatedApp);
  runPrefetch('route:/', loadHomePage);
}
