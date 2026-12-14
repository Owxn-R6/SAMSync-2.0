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
export const loadServerOverviewPage = () => import('./pages/ServerOverviewPage');
export const loadReportingPage = () => import('./pages/ReportingPage');
export const loadBugsFeaturesPage = () => import('./pages/BugsFeaturesPage');
export const loadCasesPage = () => import('./pages/CasesPage');
export const loadCaseDetailPage = () => import('./pages/CaseDetailPage');
export const loadServiceNowMappingPage = () => import('./pages/ServiceNowMappingPage');
export const loadUsersRolesPage = () => import('./pages/UsersRolesPage');
export const loadApiInstancesPage = () => import('./pages/ApiInstancesPage');
export const loadPageStudioPage = () => import('./pages/PageStudioPage');
export const loadAutomationEditorPage = () => import('./pages/AutomationEditorPage');
export const loadCalendarPage = () => import('./pages/CalendarPage');
export const loadCalendarAdminPage = () => import('./pages/CalendarAdminPage');
export const loadCustomPageView = () => import('./pages/CustomPageView');

const ROUTE_LOADERS: { prefix: string; exact?: boolean; loader: () => Promise<unknown> }[] = [
  { prefix: '/', exact: true, loader: loadHomePage },
  { prefix: '/accounts', loader: loadAccountsPage },
  { prefix: '/consultancy', loader: loadConsultancyPage },
  { prefix: '/tasks', loader: loadTasksPage },
  { prefix: '/documents', loader: loadDocumentsPage },
  { prefix: '/servers', loader: loadServerOverviewPage },
  { prefix: '/reporting', loader: loadReportingPage },
  { prefix: '/bugs-features', loader: loadBugsFeaturesPage },
  { prefix: '/cases', loader: loadCasesPage },
  { prefix: '/mappings', loader: loadServiceNowMappingPage },
  { prefix: '/users', loader: loadUsersRolesPage },
  { prefix: '/api-instances', loader: loadApiInstancesPage },
  { prefix: '/automation', loader: loadAutomationEditorPage },
  { prefix: '/calendar-admin', loader: loadCalendarAdminPage },
  { prefix: '/calendar', loader: loadCalendarPage },
  { prefix: '/studio', loader: loadPageStudioPage },
  { prefix: '/custom/', loader: loadCustomPageView },
];

/** Preloads the chunk for a sidebar route on hover or focus so navigation feels instant. */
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
