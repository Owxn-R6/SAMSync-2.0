import React, { lazy, useCallback, useEffect, useState } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { X } from 'lucide-react';
import { adminApi, ApiError } from './api/adminApi';
import { useReconnectCount } from './api/connection';
import { draftKeeper } from './utils/draftKeeper';
import { ConnectionSignInReturn } from './components/ConnectionSignInReturn';
import { Layout } from './components/Layout';
import { ChangeTemporaryPasswordPage } from './pages/ChangeTemporaryPasswordPage';
import { LoginPage } from './pages/LoginPage';
import { OverviewPage } from './pages/OverviewPage';
import { AuthMeResponse, HealthResponse } from './types';

const ApiClientsPage = lazy(() => import('./pages/ApiClientsPage').then((m) => ({ default: m.ApiClientsPage })));
const AuditLogPage = lazy(() => import('./pages/AuditLogPage').then((m) => ({ default: m.AuditLogPage })));
const AutomationPage = lazy(() => import('./pages/AutomationPage').then((m) => ({ default: m.AutomationPage })));
const ConnectionsPage = lazy(() => import('./pages/ConnectionsPage').then((m) => ({ default: m.ConnectionsPage })));
const DatabaseExplorerPage = lazy(() => import('./pages/DatabaseExplorerPage').then((m) => ({ default: m.DatabaseExplorerPage })));
const DocsPage = lazy(() => import('./pages/DocsPage').then((m) => ({ default: m.DocsPage })));
const DocumentStudioPage = lazy(() => import('./pages/DocumentStudioPage').then((m) => ({ default: m.DocumentStudioPage })));
const ImportPage = lazy(() => import('./pages/ImportPage').then((m) => ({ default: m.ImportPage })));
const ListsPage = lazy(() => import('./pages/ListsPage').then((m) => ({ default: m.ListsPage })));
const PageStudioPage = lazy(() => import('./pages/PageStudioPage').then((m) => ({ default: m.PageStudioPage })));
const ScheduledJobsPage = lazy(() => import('./pages/ScheduledJobsPage').then((m) => ({ default: m.ScheduledJobsPage })));
const SettingsPage = lazy(() => import('./pages/SettingsPage').then((m) => ({ default: m.SettingsPage })));
const UsersPage = lazy(() => import('./pages/UsersPage').then((m) => ({ default: m.UsersPage })));

interface ToastItem {
  id: number;
  msg: string;
  kind: 'info' | 'error';
}

export const App: React.FC = () => {
  const [me, setMe] = useState<AuthMeResponse | null>(null);
  const [health, setHealth] = useState<HealthResponse | null>(null);
  const [pendingRequests, setPendingRequests] = useState(0);
  const [authChecked, setAuthChecked] = useState(false);
  const [accessDenied, setAccessDenied] = useState(false);
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const [unreachable, setUnreachable] = useState(false);
  const [sessionExpired, setSessionExpired] = useState(false);
  const reconnects = useReconnectCount();

  const closeToast = useCallback((id: number) => setToasts((prev) => prev.filter((t) => t.id !== id)), []);

  const pushToast = useCallback((msg: string, kind: 'info' | 'error' = 'info') => {
    const id = Date.now() + Math.random();
    // A repeated error replaces itself instead of piling up
    setToasts((prev) => [...prev.filter((t) => t.kind !== 'error' || t.msg !== msg), { id, msg, kind }]);
    // Errors stay until closed
    if (kind === 'error') return;
    window.setTimeout(() => closeToast(id), 4000);
  }, [closeToast]);

  const refreshAccessRequestsCount = useCallback(async () => {
    try {
      const res = await adminApi.get<{ pendingCount: number }>('/api/users/access-requests');
      setPendingRequests(res.pendingCount ?? 0);
    } catch {
      setPendingRequests(0);
    }
  }, []);

  const refreshState = useCallback(
    () =>
      Promise.all([
        adminApi.get<AuthMeResponse>('/api/auth/me'),
        adminApi.get<HealthResponse>('/api/health').catch(() => null),
      ])
        .then(async ([meRes, healthRes]) => {
          setUnreachable(false);
          setSessionExpired(false);
          setHealth(healthRes);
          if (!meRes.isAdmin) {
            setMe(null);
            setAccessDenied(true);
          } else {
            setAccessDenied(false);
            setMe(meRes);
            // Issue #12: the API refuses everything else until a temporary password is changed
            if (!meRes.mustChangePassword) {
              await refreshAccessRequestsCount();
            }
          }
        })
        .catch((err) => {
          if (err instanceof ApiError && err.status === 401) {
            setUnreachable(false);
            setMe(null);
          } else {
            setUnreachable(true);
          }
        })
        .finally(() => setAuthChecked(true)),
    [refreshAccessRequestsCount]
  );

  useEffect(() => {
    void refreshState();
  }, [refreshState, reconnects]);

  useEffect(() => {
    // The browser stays on the same address, so signing in again comes back to the same page
    const onUnauthorized = () => {
      draftKeeper.keep(); // before the sign-in screen replaces the page
      setSessionExpired(true);
      setMe(null);
    };
    // An API call no page caught still gets a message
    const onRejection = (e: PromiseRejectionEvent) => {
      if (!(e.reason instanceof ApiError)) return;
      e.preventDefault();
      if (e.reason.status !== 401) pushToast(e.reason.message, 'error');
    };
    window.addEventListener('samsync:unauthorized', onUnauthorized);
    window.addEventListener('unhandledrejection', onRejection);
    return () => {
      window.removeEventListener('samsync:unauthorized', onUnauthorized);
      window.removeEventListener('unhandledrejection', onRejection);
    };
  }, [pushToast]);

  const signedInAs = me && !me.mustChangePassword ? me.email : undefined;
  useEffect(() => {
    if (signedInAs) draftKeeper.signedIn(signedInAs);
  }, [signedInAs]);

  // Not signed in only because the API couldn't be asked: keep asking
  useEffect(() => {
    if (!unreachable || me) return;
    const timer = window.setInterval(() => void refreshState(), 10_000);
    return () => window.clearInterval(timer);
  }, [unreachable, me, refreshState]);

  const handleLogout = async () => {
    await adminApi.post('/api/auth/logout', {}).catch(() => undefined);
    draftKeeper.clear();
    setSessionExpired(false);
    setMe(null);
  };

  if (!authChecked) {
    return (
      <div className="login-shell">
        <div style={{ color: 'var(--muted)' }}>Loading Admin console...</div>
      </div>
    );
  }

  if (accessDenied) {
    return (
      <div className="login-shell">
        <div className="login-card">
          <div className="login-card-header">
            <strong>Access Restricted</strong>
          </div>
          <div className="login-card-body">
            <div className="banner banner-error" style={{ marginBottom: 0 }}>
              Your account does not hold the <code>Admin</code> role required for the Admin console.
            </div>
            <button type="button" className="btn" onClick={() => void handleLogout().then(() => setAccessDenied(false))}>
              Sign out and switch account
            </button>
          </div>
        </div>
      </div>
    );
  }

  if (!me && unreachable) {
    return (
      <div className="login-shell">
        <div className="login-card" role="alert">
          <div className="login-card-header">
            <strong>Can't reach the Admin console</strong>
          </div>
          <div className="login-card-body">
            <p>Check your connection. This page carries on by itself when the service is back.</p>
            <button type="button" className="btn" onClick={() => void refreshState()}>
              Retry
            </button>
          </div>
        </div>
      </div>
    );
  }

  if (!me) {
    return <LoginPage onLoggedIn={refreshState} sessionExpired={sessionExpired} />;
  }

  if (me.mustChangePassword) {
    return <ChangeTemporaryPasswordPage email={me.email} onChanged={refreshState} onLogout={handleLogout} />;
  }

  return (
    <BrowserRouter>
      <ConnectionSignInReturn onToast={pushToast} />
      <Routes>
        <Route element={<Layout me={me} health={health} pendingRequests={pendingRequests} onLogout={handleLogout} />}>
          <Route path="/" element={<OverviewPage health={health} onRefreshGlobal={refreshState} />} />
          <Route
            path="/users"
            element={<UsersPage currentUserId={me.id} onToast={pushToast} onRequestsChanged={refreshAccessRequestsCount} />}
          />
          <Route path="/api-clients" element={<ApiClientsPage onToast={pushToast} />} />
          <Route path="/automation" element={<AutomationPage onToast={pushToast} />} />
          <Route path="/scheduled-jobs" element={<ScheduledJobsPage onToast={pushToast} />} />
          <Route path="/pages" element={<PageStudioPage onToast={pushToast} />} />
          <Route path="/document-studio" element={<DocumentStudioPage onToast={pushToast} />} />
          <Route path="/connections/:vendor?/:platform?" element={<ConnectionsPage onToast={pushToast} currentUserId={me.id} syncUrl={health?.samsyncSiteUrl} />} />
          <Route path="/snow-atlas" element={<Navigate to="/connections" replace />} />
          <Route path="/import" element={<ImportPage onToast={pushToast} />} />
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="/lists" element={<ListsPage />} />
          <Route path="/database" element={<DatabaseExplorerPage />} />
          <Route path="/audit" element={<AuditLogPage onToast={pushToast} />} />
          <Route path="/docs" element={<DocsPage health={health} onToast={pushToast} />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>

      {toasts.length > 0 && (
        <div className="toast-stack" role="status" aria-live="polite">
          {toasts.map((t) => (
            <div key={t.id} className={`toast ${t.kind === 'error' ? 'error' : ''}`}>
              <span>{t.msg}</span>
              {t.kind === 'error' && (
                <button type="button" className="btn btn-sm btn-ghost" aria-label="Close" onClick={() => closeToast(t.id)}>
                  <X size={13} />
                </button>
              )}
            </div>
          ))}
        </div>
      )}
    </BrowserRouter>
  );
};

export default App;
