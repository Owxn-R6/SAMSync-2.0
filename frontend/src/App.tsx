import React, { Suspense, lazy } from 'react';
import { Unreachable } from './components/Unreachable';
import { useRole } from './auth/RoleContext';
import { RoleProvider } from './auth/RoleProvider';
import { ThemeProvider } from './context/ThemeProvider';
import { ToastProvider } from './context/ToastProvider';
import { loadAuthenticatedApp } from './routePrefetch';

const LoginPage = lazy(() => import('./pages/LoginPage').then((m) => ({ default: m.LoginPage })));
const AuthenticatedApp = lazy(() => loadAuthenticatedApp());
const SetPasswordPage = lazy(() => import('./pages/SetPasswordPage').then((m) => ({ default: m.SetPasswordPage })));
const UnsubscribePage = lazy(() => import('./pages/UnsubscribePage').then((m) => ({ default: m.UnsubscribePage })));
const ImpersonatePage = lazy(() => import('./pages/ImpersonatePage').then((m) => ({ default: m.ImpersonatePage })));

function readHadSessionHint(): boolean {
  try {
    return window.sessionStorage.getItem('samsync_had_session') === '1';
  } catch {
    return false;
  }
}

const AuthLoadingSkeleton: React.FC = () => {
  if (readHadSessionHint()) {
    return (
      <div className="auth-loading-shell" role="status" aria-busy="true" aria-label="Loading workspace">
        <div className="auth-loading-sidebar" aria-hidden="true">
          <div className="skeleton-bar" style={{ width: '58%', height: 24, marginBottom: 24 }} />
          <div className="skeleton-bar" style={{ width: '82%', height: 14, marginBottom: 12 }} />
          <div className="skeleton-bar" style={{ width: '74%', height: 14, marginBottom: 12 }} />
          <div className="skeleton-bar" style={{ width: '86%', height: 14, marginBottom: 12 }} />
          <div className="skeleton-bar" style={{ width: '68%', height: 14 }} />
        </div>
        <div className="auth-loading-main" aria-hidden="true">
          <div className="auth-loading-topbar">
            <div className="skeleton-bar" style={{ width: 160, height: 18 }} />
            <div className="skeleton-bar" style={{ width: 120, height: 18 }} />
          </div>
          <div className="route-skeleton">
            <div className="skeleton-bar skeleton-title" />
            <div className="skeleton-grid">
              <div className="skeleton-card" />
              <div className="skeleton-card" />
              <div className="skeleton-card" />
            </div>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="auth-loading-card-wrap" role="status" aria-busy="true" aria-label="Verifying session">
      <div className="auth-loading-card" aria-hidden="true">
        <div className="skeleton-bar" style={{ width: 96, height: 26, marginBottom: 22 }} />
        <div className="skeleton-bar" style={{ width: '72%', height: 20, marginBottom: 10 }} />
        <div className="skeleton-bar" style={{ width: '90%', height: 14, marginBottom: 24 }} />
        <div className="skeleton-bar" style={{ width: '100%', height: 38, marginBottom: 14 }} />
        <div className="skeleton-bar" style={{ width: '100%', height: 38, marginBottom: 20 }} />
        <div className="skeleton-bar" style={{ width: '100%', height: 40 }} />
      </div>
    </div>
  );
};

const AuthGate: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { authStatus, user } = useRole();

  if (authStatus === 'loading') {
    return <AuthLoadingSkeleton />;
  }

  if (authStatus === 'unreachable') {
    return <Unreachable />;
  }

  if (authStatus === 'unauthenticated' || user?.mustChangePassword) {
    return (
      <Suspense fallback={<AuthLoadingSkeleton />}>
        <LoginPage />
      </Suspense>
    );
  }

  return <Suspense fallback={<AuthLoadingSkeleton />}>{children}</Suspense>;
};

export const App: React.FC = () => {
  // Issue #148: a set-your-password or reset link works whoever is signed in on this browser
  if (window.location.pathname === '/set-password') {
    return (
      <ThemeProvider>
        <Suspense fallback={<AuthLoadingSkeleton />}>
          <SetPasswordPage />
        </Suspense>
      </ThemeProvider>
    );
  }

  // The admin console's impersonation link, which signs this browser in as the chosen user
  if (window.location.pathname === '/impersonate') {
    return (
      <ThemeProvider>
        <Suspense fallback={<AuthLoadingSkeleton />}>
          <ImpersonatePage />
        </Suspense>
      </ThemeProvider>
    );
  }

  // Issue #138: a mailing list's unsubscribe link, opened by customers who have no Sync account
  if (window.location.pathname === '/unsubscribe') {
    return (
      <ThemeProvider>
        <Suspense fallback={<AuthLoadingSkeleton />}>
          <UnsubscribePage />
        </Suspense>
      </ThemeProvider>
    );
  }

  return (
    <ThemeProvider>
      <ToastProvider>
        <RoleProvider>
          <AuthGate>
            <AuthenticatedApp />
          </AuthGate>
        </RoleProvider>
      </ToastProvider>
    </ThemeProvider>
  );
};

export default App;
