import React from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { RoleProvider, useRole } from './auth/RoleContext';
import { LoginPage } from './pages/LoginPage';
import { Layout } from './components/Layout';
import { PageContentProvider } from './context/PageContentContext';
import { SamSyncDataProvider } from './context/SamSyncDataContext';
import { ThemeProvider } from './context/ThemeContext';
import { ToastProvider } from './context/ToastContext';
import { AccountDetailPage } from './pages/AccountDetailPage';
import { AccountsPage } from './pages/AccountsPage';
import { BugsFeaturesPage } from './pages/BugsFeaturesPage';
import { CaseDetailPage } from './pages/CaseDetailPage';
import { CasesPage } from './pages/CasesPage';
import { ConsultancyDetailPage } from './pages/ConsultancyDetailPage';
import { ConsultancyPage } from './pages/ConsultancyPage';
import { CustomPageView } from './pages/CustomPageView';
import { DocumentDetailPage } from './pages/DocumentDetailPage';
import { DocumentsPage } from './pages/DocumentsPage';
import { HomePage } from './pages/HomePage';
import { PageStudioPage } from './pages/PageStudioPage';
import { ReportingPage } from './pages/ReportingPage';
import { ServerOverviewPage } from './pages/ServerOverviewPage';
import { ServiceNowMappingPage } from './pages/ServiceNowMappingPage';
import { TasksPage } from './pages/TasksPage';
import { UsersRolesPage } from './pages/UsersRolesPage';

const AuthGate: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { authStatus, user } = useRole();

  if (authStatus === 'loading') {
    return (
      <div
        style={{
          minHeight: '100vh',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          background: 'var(--bg)',
          color: 'var(--muted)',
          fontWeight: 600,
        }}
      >
        Verifying session...
      </div>
    );
  }

  if (authStatus === 'unauthenticated' || user?.mustChangePassword) {
    return <LoginPage />;
  }

  return <>{children}</>;
};

export const App: React.FC = () => {
  return (
    <ThemeProvider>
      <ToastProvider>
        <RoleProvider>
          <AuthGate>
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
                    <Route path="/studio" element={<PageStudioPage />} />
                    <Route path="/custom/:slug" element={<CustomPageView />} />
                    <Route path="*" element={<Navigate to="/" replace />} />
                  </Route>
                </Routes>
                </BrowserRouter>
              </PageContentProvider>
            </SamSyncDataProvider>
          </AuthGate>
        </RoleProvider>
      </ToastProvider>
    </ThemeProvider>
  );
};

export default App;
