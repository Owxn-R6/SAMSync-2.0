import React from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { RoleProvider } from './auth/RoleContext';
import { Layout } from './components/Layout';
import { PageContentProvider } from './context/PageContentContext';
import { AccountsPage } from './pages/AccountsPage';
import { BugsFeaturesPage } from './pages/BugsFeaturesPage';
import { CasesPage } from './pages/CasesPage';
import { ConsultancyPage } from './pages/ConsultancyPage';
import { CustomPageView } from './pages/CustomPageView';
import { DocumentsPage } from './pages/DocumentsPage';
import { HomePage } from './pages/HomePage';
import { PageStudioPage } from './pages/PageStudioPage';
import { ReportingPage } from './pages/ReportingPage';
import { ServerOverviewPage } from './pages/ServerOverviewPage';
import { ServiceNowMappingPage } from './pages/ServiceNowMappingPage';
import { TasksPage } from './pages/TasksPage';
import { UsersRolesPage } from './pages/UsersRolesPage';

export const App: React.FC = () => {
  return (
    <RoleProvider>
      <PageContentProvider>
        <BrowserRouter>
          <Routes>
            <Route element={<Layout />}>
              <Route path="/" element={<HomePage />} />
              <Route path="/accounts" element={<AccountsPage />} />
              <Route path="/consultancy" element={<ConsultancyPage />} />
              <Route path="/tasks" element={<TasksPage />} />
              <Route path="/documents" element={<DocumentsPage />} />
              <Route path="/servers" element={<ServerOverviewPage />} />
              <Route path="/reporting" element={<ReportingPage />} />
              <Route path="/bugs-features" element={<BugsFeaturesPage />} />
              <Route path="/cases" element={<CasesPage />} />
              <Route path="/mappings" element={<ServiceNowMappingPage />} />
              <Route path="/users" element={<UsersRolesPage />} />
              <Route path="/studio" element={<PageStudioPage />} />
              <Route path="/custom/:slug" element={<CustomPageView />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Route>
          </Routes>
        </BrowserRouter>
      </PageContentProvider>
    </RoleProvider>
  );
};

export default App;
