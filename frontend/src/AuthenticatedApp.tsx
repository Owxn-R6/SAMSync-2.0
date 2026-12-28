import React, { lazy } from 'react';
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { Layout } from './components/Layout';
import { PageContentProvider } from './context/PageContentProvider';
import { SamSyncDataProvider } from './context/SamSyncDataProvider';
import {
  loadAccountDetailPage,
  loadAccountsPage,
  loadCalendarAdminPage,
  loadCalendarPage,
  loadCaseDetailPage,
  loadCasesPage,
  loadHotCustomersPage,
  loadConsultancyDetailPage,
  loadConsultancyPage,
  loadCustomPageView,
  loadDataQualityPage,
  loadDocumentDetailPage,
  loadDocumentsPage,
  loadHomePage,
  loadReportingPage,
  loadServiceNowMappingPage,
  loadProductReleasesPage,
  loadProblemsPage,
  loadMailingListPage,
  loadHelpPage,
  loadEstateHealthPage,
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
const DocumentsPage = lazy(() => loadDocumentsPage().then((m) => ({ default: m.DocumentsPage })));
const DocumentDetailPage = lazy(() =>
  loadDocumentDetailPage().then((m) => ({ default: m.DocumentDetailPage }))
);
const ReportingPage = lazy(() => loadReportingPage().then((m) => ({ default: m.ReportingPage })));
const CasesPage = lazy(() => loadCasesPage().then((m) => ({ default: m.CasesPage })));
const HotCustomersPage = lazy(() => loadHotCustomersPage().then((m) => ({ default: m.HotCustomersPage })));
const CaseDetailPage = lazy(() =>
  loadCaseDetailPage().then((m) => ({ default: m.CaseDetailPage }))
);
const ServiceNowMappingPage = lazy(() =>
  loadServiceNowMappingPage().then((m) => ({ default: m.ServiceNowMappingPage }))
);
const CalendarPage = lazy(() =>
  loadCalendarPage().then((m) => ({ default: m.CalendarPage }))
);
const CalendarAdminPage = lazy(() =>
  loadCalendarAdminPage().then((m) => ({ default: m.CalendarAdminPage }))
);
const ReleaseCapturePage = lazy(() =>
  import('./pages/ReleaseCapturePage').then((m) => ({ default: m.ReleaseCapturePage }))
);
const ProductReleasesPage = lazy(() =>
  loadProductReleasesPage().then((m) => ({ default: m.ProductReleasesPage }))
);
const ProductReleaseDetailPage = lazy(() =>
  loadProductReleasesPage().then((m) => ({ default: m.ProductReleaseDetailPage }))
);
const ProblemsPage = lazy(() => loadProblemsPage().then((m) => ({ default: m.ProblemsPage })));
const ProblemDetailPage = lazy(() => loadProblemsPage().then((m) => ({ default: m.ProblemDetailPage })));
const MailingListPage = lazy(() => loadMailingListPage().then((m) => ({ default: m.MailingListPage })));
const DataQualityPage = lazy(() => loadDataQualityPage().then((m) => ({ default: m.DataQualityPage })));
const HelpPage = lazy(() => loadHelpPage().then((m) => ({ default: m.HelpPage })));
const EstateHealthPage = lazy(() =>
  loadEstateHealthPage().then((m) => ({ default: m.EstateHealthPage }))
);
const CustomPageView = lazy(() =>
  loadCustomPageView().then((m) => ({ default: m.CustomPageView }))
);

// Reporting reads ?tab= only as it opens, so each visit (Ctrl+K to another tab) opens it afresh
const Reporting: React.FC = () => <ReportingPage key={useLocation().key} />;

export const AuthenticatedApp: React.FC = () => {
  return (
    <SamSyncDataProvider>
      <PageContentProvider>
        <BrowserRouter>
          <Routes>
            <Route element={<Layout />}>
              <Route path="/" element={<HomePage />} />
              <Route path="/estate-health" element={<EstateHealthPage />} />
              <Route path="/accounts" element={<AccountsPage />} />
              <Route path="/accounts/:id" element={<AccountDetailPage />} />
              <Route path="/consultancy" element={<ConsultancyPage />} />
              <Route path="/consultancy/:id" element={<ConsultancyDetailPage />} />
              <Route path="/tasks" element={<Navigate to="/consultancy?tab=tasks" replace />} />
              <Route path="/documents" element={<DocumentsPage />} />
              <Route path="/documents/:id" element={<DocumentDetailPage />} />
              <Route path="/reporting" element={<Reporting />} />
              <Route path="/hot" element={<HotCustomersPage />} />
              <Route path="/cases" element={<CasesPage />} />
              <Route path="/cases/:id" element={<CaseDetailPage />} />
              <Route path="/problems" element={<ProblemsPage />} />
              <Route path="/problems/:id" element={<ProblemDetailPage />} />
              <Route path="/mappings" element={<ServiceNowMappingPage />} />
              <Route path="/data-quality" element={<DataQualityPage />} />
              <Route path="/mailing-list" element={<MailingListPage />} />
              <Route path="/calendar" element={<CalendarPage />} />
              <Route path="/calendar-admin" element={<CalendarAdminPage />} />
              <Route path="/releases/capture" element={<ReleaseCapturePage />} />
              <Route path="/releases" element={<ProductReleasesPage />} />
              <Route path="/releases/:slug" element={<ProductReleaseDetailPage />} />
              <Route path="/help" element={<HelpPage />} />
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
