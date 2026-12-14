import React, { lazy } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { Layout } from './components/Layout';
import { PageContentProvider } from './context/PageContentContext';
import { SamSyncDataProvider } from './context/SamSyncDataContext';
import {
  loadAccountDetailPage,
  loadAccountsPage,
  loadAutomationEditorPage,
  loadBugsFeaturesPage,
  loadCalendarAdminPage,
  loadCalendarPage,
  loadCaseDetailPage,
  loadCasesPage,
  loadConsultancyDetailPage,
  loadConsultancyPage,
  loadCustomPageView,
  loadDocumentDetailPage,
  loadDocumentsPage,
  loadHomePage,
  loadPageStudioPage,
  loadReportingPage,
  loadServerOverviewPage,
  loadServiceNowMappingPage,
  loadTasksPage,
  loadUsersRolesPage,
  loadApiInstancesPage,
} from './routePrefetch';

const HomePage = lazy(() => loadHomePage().then((m) => ({ default: m.HomePage })));
const AccountsPage = lazy(() => loadAccountsPage().then((m) => ({ default: m.AccountsPage })));
const AccountDetailPage = lazy(() =>
  loadAccountDetailPage().then((m) => ({ default: m.AccountDetailPage }))
);
const ConsultancyPage = lazy(() =>
  loadConsultancyPage().then((m) => ({ default: m.ConsultancyPage }))
);
const ConsultancyDetailPage = lazy(() =>
  loadConsultancyDetailPage().then((m) => ({ default: m.ConsultancyDetailPage }))
);
const TasksPage = lazy(() => loadTasksPage().then((m) => ({ default: m.TasksPage })));
const DocumentsPage = lazy(() => loadDocumentsPage().then((m) => ({ default: m.DocumentsPage })));
const DocumentDetailPage = lazy(() =>
  loadDocumentDetailPage().then((m) => ({ default: m.DocumentDetailPage }))
);
const ServerOverviewPage = lazy(() =>
  loadServerOverviewPage().then((m) => ({ default: m.ServerOverviewPage }))
);
const ReportingPage = lazy(() => loadReportingPage().then((m) => ({ default: m.ReportingPage })));
const BugsFeaturesPage = lazy(() =>
  loadBugsFeaturesPage().then((m) => ({ default: m.BugsFeaturesPage }))
);
const CasesPage = lazy(() => loadCasesPage().then((m) => ({ default: m.CasesPage })));
const CaseDetailPage = lazy(() =>
  loadCaseDetailPage().then((m) => ({ default: m.CaseDetailPage }))
);
const ServiceNowMappingPage = lazy(() =>
  loadServiceNowMappingPage().then((m) => ({ default: m.ServiceNowMappingPage }))
);
const UsersRolesPage = lazy(() =>
  loadUsersRolesPage().then((m) => ({ default: m.UsersRolesPage }))
);
const ApiInstancesPage = lazy(() =>
  loadApiInstancesPage().then((m) => ({ default: m.ApiInstancesPage }))
);
const PageStudioPage = lazy(() =>
  loadPageStudioPage().then((m) => ({ default: m.PageStudioPage }))
);
const AutomationEditorPage = lazy(() =>
  loadAutomationEditorPage().then((m) => ({ default: m.AutomationEditorPage }))
);
const CalendarPage = lazy(() =>
  loadCalendarPage().then((m) => ({ default: m.CalendarPage }))
);
const CalendarAdminPage = lazy(() =>
  loadCalendarAdminPage().then((m) => ({ default: m.CalendarAdminPage }))
);
const CustomPageView = lazy(() =>
  loadCustomPageView().then((m) => ({ default: m.CustomPageView }))
);

export const AuthenticatedApp: React.FC = () => {
  return (
    <SamSyncDataProvider>
      <PageContentProvider>
        <BrowserRouter>
          <Routes>
            <Route element={<Layout />}>
              <Route path="/" element={<HomePage />} />
              <Route path="/accounts" element={<AccountsPage />} />
              <Route path="/accounts/:id" element={<AccountDetailPage />} />
              <Route path="/consultancy" element={<ConsultancyPage />} />
              <Route path="/consultancy/:id" element={<ConsultancyDetailPage />} />
              <Route path="/tasks" element={<TasksPage />} />
              <Route path="/documents" element={<DocumentsPage />} />
              <Route path="/documents/:id" element={<DocumentDetailPage />} />
              <Route path="/servers" element={<ServerOverviewPage />} />
              <Route path="/reporting" element={<ReportingPage />} />
              <Route path="/bugs-features" element={<BugsFeaturesPage />} />
              <Route path="/cases" element={<CasesPage />} />
              <Route path="/cases/:id" element={<CaseDetailPage />} />
              <Route path="/mappings" element={<ServiceNowMappingPage />} />
              <Route path="/users" element={<UsersRolesPage />} />
              <Route path="/api-instances" element={<ApiInstancesPage />} />
              <Route path="/automation" element={<AutomationEditorPage />} />
              <Route path="/calendar" element={<CalendarPage />} />
              <Route path="/calendar-admin" element={<CalendarAdminPage />} />
              <Route path="/studio" element={<PageStudioPage />} />
              <Route path="/custom/:slug" element={<CustomPageView />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Route>
          </Routes>
        </BrowserRouter>
      </PageContentProvider>
    </SamSyncDataProvider>
  );
};

export default AuthenticatedApp;
