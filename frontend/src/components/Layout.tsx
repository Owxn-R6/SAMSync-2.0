import React, { Suspense, lazy, useEffect, useState } from 'react';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import {
  Activity,
  BarChart3,
  Bell,
  Briefcase,
  Bug,
  Building2,
  Calendar,
  CalendarCog,
  CheckSquare,
  Code2,
  FileCode2,
  FileText,
  GitBranch,
  HelpCircle,
  Home,
  KeyRound,
  Link2,
  type LucideIcon,
  Menu,
  Moon,
  Pencil,
  Search,
  ShieldAlert,
  Sun,
  Ticket,
  Users,
  Workflow,
} from 'lucide-react';
import { SamSyncLogo } from './SamSyncLogo';
import { NotificationCenter } from './NotificationCenter';
import { useRole } from '../auth/RoleContext';
import { usePageContent } from '../context/PageContentContext';
import { useTheme } from '../context/ThemeContext';
import { useToast } from '../context/ToastContext';
import { prefetchRoute } from '../routePrefetch';
import { AccessRequestsResponse, RoleName } from '../types';
import { PageOverrideBanner } from './PageHeaderBanner';

const CommandPalette = lazy(() =>
  import('./CommandPalette').then((m) => ({ default: m.CommandPalette }))
);
const HelpDrawer = lazy(() =>
  import('./HelpDrawer').then((m) => ({ default: m.HelpDrawer }))
);
const PageEditorDrawer = lazy(() =>
  import('./PageHeaderBanner').then((m) => ({ default: m.PageEditorDrawer }))
);

interface NavGroup {
  label: string;
  items: { to: string; label: string; icon: LucideIcon; end?: boolean }[];
}

const NAV_GROUPS: NavGroup[] = [
  {
    label: 'Workspace',
    items: [
      { to: '/', label: 'Home', icon: Home, end: true },
      { to: '/accounts', label: 'Accounts', icon: Building2 },
      { to: '/calendar', label: 'Calendar', icon: Calendar },
      { to: '/consultancy', label: 'Consultancy', icon: Briefcase },
      { to: '/tasks', label: 'Consultancy Tasks', icon: CheckSquare },
    ],
  },
  {
    label: 'Operations & Health',
    items: [
      { to: '/documents', label: 'Documents', icon: FileText },
      { to: '/servers', label: 'Server Overview', icon: Activity },
      { to: '/reporting', label: 'Reporting', icon: BarChart3 },
      { to: '/cases', label: 'Cases', icon: Ticket },
    ],
  },
  {
    label: 'Governance',
    items: [
      { to: '/mappings', label: 'ServiceNow Mappings', icon: Link2 },
      { to: '/bugs-features', label: 'Bugs & Features', icon: Bug },
    ],
  },
];

const ALL_NAV_ITEMS = NAV_GROUPS.flatMap((g) => g.items);

export const Layout: React.FC = () => {
  const {
    role,
    setRole,
    currentUserName,
    can,
    authStatus,
    isAuthenticatedMode,
    impersonation,
    isImpersonating,
    stopImpersonation,
    logout,
  } = useRole();
  const [collapsed, setCollapsed] = useState(false);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const [apiConnected, setApiConnected] = useState(isAuthenticatedMode);
  const [editorOpen, setEditorOpen] = useState(false);
  const [paletteOpen, setPaletteOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  const [adminAlertCount, setAdminAlertCount] = useState(0);
  const [stoppingImpersonation, setStoppingImpersonation] = useState(false);
  const { customPages, getOverride } = usePageContent();
  const { theme, toggleTheme } = useTheme();
  const { showToast } = useToast();
  const location = useLocation();
  const navigate = useNavigate();
  const canManageUsers = can('users:manage');
  const canEditPages = can('pages:edit');
  const canManageAutomation = can('automation:manage');
  const canManageCalendar = can('calendar:manage');

  useEffect(() => {
    setMobileNavOpen(false);
  }, [location.pathname]);

  useEffect(() => {
    let cancelled = false;
    const checkHealth = () => {
      if (document.visibilityState === 'hidden') return;
      fetch('/api/health')
        .then((r) => {
          if (!cancelled) setApiConnected(r.ok);
        })
        .catch(() => {
          if (!cancelled) setApiConnected(false);
        });
    };

    if (isAuthenticatedMode) {
      setApiConnected(true);
    } else {
      checkHealth();
    }

    const intervalId = window.setInterval(checkHealth, 60_000);
    const onOnline = () => checkHealth();
    const onOffline = () => setApiConnected(false);
    window.addEventListener('online', onOnline);
    window.addEventListener('offline', onOffline);

    return () => {
      cancelled = true;
      window.clearInterval(intervalId);
      window.removeEventListener('online', onOnline);
      window.removeEventListener('offline', onOffline);
    };
  }, [isAuthenticatedMode]);

  useEffect(() => {
    if (!canManageUsers || !isAuthenticatedMode) {
      setAdminAlertCount(0);
      return;
    }

    let cancelled = false;
    let lastFetchedAt = 0;

    const refreshAlerts = async () => {
      try {
        const res = await fetch('/api/auth/access-requests', { credentials: 'include' });
        if (!res.ok || cancelled) return;
        lastFetchedAt = Date.now();
        const data = (await res.json()) as AccessRequestsResponse;
        if (!cancelled) {
          setAdminAlertCount((data.pendingCount ?? 0) + (data.passwordResetAlerts?.length ?? 0));
        }
      } catch {
        // Ignore transient network errors for background alert poll
      }
    };

    void refreshAlerts();
    const onUpdated = () => void refreshAlerts();
    const onVisibilityChange = () => {
      if (document.visibilityState === 'visible' && Date.now() - lastFetchedAt > 60_000) {
        void refreshAlerts();
      }
    };
    window.addEventListener('samsync:access-requests-updated', onUpdated);
    document.addEventListener('visibilitychange', onVisibilityChange);
    return () => {
      cancelled = true;
      window.removeEventListener('samsync:access-requests-updated', onUpdated);
      document.removeEventListener('visibilitychange', onVisibilityChange);
    };
  }, [canManageUsers, isAuthenticatedMode]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setPaletteOpen((prev) => !prev);
      } else if (e.key === 'Escape') {
        setMobileNavOpen(false);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  const routeSearchParams = new URLSearchParams(location.search);
  const isVisualWorkflowTab =
    location.pathname === '/automation' && routeSearchParams.get('tab') === 'visual';
  const isAutomationRulesTab =
    location.pathname === '/automation' && !isVisualWorkflowTab;

  const currentNav = ALL_NAV_ITEMS.find((n) =>
    n.end ? location.pathname === n.to : location.pathname.startsWith(n.to)
  );
  const currentCustom = customPages.find((p) => `/custom/${p.slug}` === location.pathname);
  const override = getOverride(location.pathname);

  const pageTitle =
    override?.title ||
    currentCustom?.title ||
    (location.pathname === '/studio'
      ? 'Page Studio'
      : isVisualWorkflowTab
        ? 'Visual Workflows (n8n)'
        : location.pathname === '/automation'
          ? 'Automation Editor'
          : location.pathname === '/users'
            ? 'User Management'
            : location.pathname === '/api-instances'
              ? 'API Instances'
              : currentNav?.label ?? 'SAMSync');

  const canEditCurrentPage = can('pages:edit') && location.pathname !== '/studio';

  const handleStopImpersonation = async () => {
    if (stoppingImpersonation) return;
    setStoppingImpersonation(true);
    try {
      await stopImpersonation();
      showToast('Impersonation session ended. Returned to Admin account.');
      navigate('/users');
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to stop impersonation.', 'error');
    } finally {
      setStoppingImpersonation(false);
    }
  };

  return (
    <div className="app-shell">
      {mobileNavOpen && (
        <div
          className="sidebar-backdrop"
          aria-hidden="true"
          onClick={() => setMobileNavOpen(false)}
        />
      )}

      <aside
        className={`sidebar ${collapsed ? 'collapsed' : ''} ${mobileNavOpen ? 'mobile-open' : ''}`}
        aria-label="Main navigation"
      >
        <div className="sidebar-brand">
          <Link to="/" className="brand-mark" aria-label="SAMSync Home">
            <SamSyncLogo className="brand-logo" tone="chrome" decorative />
          </Link>
          <button
            type="button"
            className="btn-icon"
            onClick={() => {
              if (window.innerWidth <= 960) {
                setMobileNavOpen(false);
              } else {
                setCollapsed((c) => !c);
              }
            }}
            aria-label={collapsed ? 'Expand sidebar navigation' : 'Collapse sidebar navigation'}
            aria-expanded={!collapsed}
            title={collapsed ? 'Expand navigation' : 'Collapse navigation'}
          >
            <Menu size={16} strokeWidth={1.5} aria-hidden="true" />
          </button>
        </div>

        <nav className="nav-list">
          {NAV_GROUPS.map((group) => (
            <React.Fragment key={group.label}>
              <div className="sidebar-group-label">{group.label}</div>
              {group.items.map((item) => {
                const Icon = item.icon;
                return (
                  <NavLink
                    key={item.to}
                    to={item.to}
                    end={item.end}
                    className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                    title={item.label}
                    onMouseEnter={() => prefetchRoute(item.to)}
                    onFocus={() => prefetchRoute(item.to)}
                  >
                    <Icon size={16} strokeWidth={1.5} aria-hidden="true" />
                    <span className="nav-label">{item.label}</span>
                  </NavLink>
                );
              })}
            </React.Fragment>
          ))}

          {customPages.length > 0 && (
            <>
              <div className="sidebar-group-label">Custom pages</div>
              {customPages.map((cp) => (
                <NavLink
                  key={cp.slug}
                  to={`/custom/${cp.slug}`}
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title={cp.title}
                  onMouseEnter={() => prefetchRoute(`/custom/${cp.slug}`)}
                  onFocus={() => prefetchRoute(`/custom/${cp.slug}`)}
                >
                  <FileCode2 size={16} strokeWidth={1.5} aria-hidden="true" />
                  <span className="nav-label">{cp.title}</span>
                </NavLink>
              ))}
            </>
          )}

          {(canManageUsers || canEditPages || canManageAutomation || canManageCalendar) && (
            <>
              <div className="sidebar-group-label">Administration</div>
              {canManageUsers && (
                <>
                  <NavLink
                    to="/users"
                    className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                    title="User Management"
                    onMouseEnter={() => prefetchRoute('/users')}
                    onFocus={() => prefetchRoute('/users')}
                  >
                    <Users size={16} strokeWidth={1.5} aria-hidden="true" />
                    <span className="nav-label">User Management</span>
                    {adminAlertCount > 0 && (
                      <span className="nav-badge" aria-label={`${adminAlertCount} pending admin alerts`}>
                        {adminAlertCount}
                      </span>
                    )}
                  </NavLink>
                  <NavLink
                    to="/api-instances"
                    className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                    title="API Instances"
                    onMouseEnter={() => prefetchRoute('/api-instances')}
                    onFocus={() => prefetchRoute('/api-instances')}
                  >
                    <KeyRound size={16} strokeWidth={1.5} aria-hidden="true" />
                    <span className="nav-label">API Instances</span>
                  </NavLink>
                </>
              )}
              {canManageAutomation && (
                <>
                  <NavLink
                    to="/automation"
                    className={() => `nav-item ${isAutomationRulesTab ? 'active' : ''}`}
                    title="Automation Editor"
                    onMouseEnter={() => prefetchRoute('/automation')}
                    onFocus={() => prefetchRoute('/automation')}
                  >
                    <Workflow size={16} strokeWidth={1.5} aria-hidden="true" />
                    <span className="nav-label">Automation Editor</span>
                  </NavLink>
                  <NavLink
                    to="/automation?tab=visual"
                    className={() => `nav-item ${isVisualWorkflowTab ? 'active' : ''}`}
                    title="Visual Workflows (n8n)"
                    onMouseEnter={() => prefetchRoute('/automation')}
                    onFocus={() => prefetchRoute('/automation')}
                  >
                    <GitBranch size={16} strokeWidth={1.5} aria-hidden="true" />
                    <span className="nav-label">Visual Workflows (n8n)</span>
                  </NavLink>
                </>
              )}
              {canManageCalendar && (
                <NavLink
                  to="/calendar-admin"
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title="Calendar Preplanning"
                  onMouseEnter={() => prefetchRoute('/calendar-admin')}
                  onFocus={() => prefetchRoute('/calendar-admin')}
                >
                  <CalendarCog size={16} strokeWidth={1.5} aria-hidden="true" />
                  <span className="nav-label">Calendar Preplanning</span>
                </NavLink>
              )}
              {canEditPages && (
                <NavLink
                  to="/studio"
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title="Page Studio"
                  onMouseEnter={() => prefetchRoute('/studio')}
                  onFocus={() => prefetchRoute('/studio')}
                >
                  <Code2 size={16} strokeWidth={1.5} aria-hidden="true" />
                  <span className="nav-label">Page Studio</span>
                </NavLink>
              )}
            </>
          )}
        </nav>

        <div className="sidebar-footer">
          {!collapsed && (
            <>
              <span className="status-inline">
                <span className={`status-dot ${apiConnected ? 'dot-green' : 'dot-muted'}`} aria-hidden="true" />
                <span>Softcat SAM Operations</span>
              </span>
              <span>Internal workspace</span>
            </>
          )}
        </div>
      </aside>

      <div className="main-area">
        <div className="topbar-sticky-wrap">
          {isImpersonating && impersonation && (
            <div className="impersonation-banner" role="status" aria-live="polite">
              <div className="impersonation-banner-text">
                <ShieldAlert size={16} strokeWidth={1.5} aria-hidden="true" />
                <span>
                  Impersonating <strong>{currentUserName}</strong> ({role}) &bull; Admin session:{' '}
                  <strong>{impersonation.impersonatedByFullName}</strong> ({impersonation.impersonatedByEmail})
                </span>
              </div>
              <button
                type="button"
                className="btn btn-primary btn-sm"
                disabled={stoppingImpersonation}
                onClick={() => void handleStopImpersonation()}
              >
                {stoppingImpersonation ? 'Stopping...' : 'Stop impersonation'}
              </button>
            </div>
          )}
          <header className="topbar">
            <div className="topbar-left">
              <button
                type="button"
                className="btn btn-ghost mobile-nav-btn"
                onClick={() => setMobileNavOpen(true)}
                aria-label="Open navigation menu"
                title="Menu"
              >
                <Menu size={16} strokeWidth={1.5} aria-hidden="true" />
              </button>
              <span className="topbar-title">{pageTitle}</span>
              <button
                type="button"
                className="btn btn-ghost"
                onClick={() => setPaletteOpen(true)}
                aria-label="Open quick jump search (Ctrl+K)"
              >
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <span>Search</span>
                <span className="kbd hide-mobile">Ctrl+K</span>
              </button>
            </div>

            <div className="topbar-right">
              <NotificationCenter apiConnected={apiConnected} />

              {canManageUsers && isAuthenticatedMode && adminAlertCount > 0 && (
                <Link
                  to="/users"
                  className="topbar-alert-pill"
                  title="Review pending access requests and password reset alerts"
                >
                  <Bell size={16} strokeWidth={1.5} aria-hidden="true" />
                  <span>
                    {adminAlertCount} {adminAlertCount === 1 ? 'alert' : 'alerts'}
                  </span>
                </Link>
              )}

              <button
                type="button"
                className="btn btn-ghost"
                onClick={() => setHelpOpen(true)}
                aria-label="Open keyboard shortcuts and SAM glossary"
                title="Shortcuts & Glossary"
              >
                <HelpCircle size={16} strokeWidth={1.5} aria-hidden="true" />
                <span className="hide-mobile">Help</span>
              </button>

              <button
                type="button"
                className="btn btn-ghost"
                onClick={toggleTheme}
                aria-label={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
                title={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
              >
                {theme === 'light' ? (
                  <Moon size={16} strokeWidth={1.5} aria-hidden="true" />
                ) : (
                  <Sun size={16} strokeWidth={1.5} aria-hidden="true" />
                )}
                <span className="hide-mobile">{theme === 'light' ? 'Dark' : 'Light'}</span>
              </button>

              {canEditCurrentPage && (
                <button
                  type="button"
                  className="btn btn-ghost"
                  onClick={() => setEditorOpen(true)}
                  title="Edit this page in browser"
                >
                  <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
                  <span className="hide-mobile">Edit page</span>
                </button>
              )}

              <span
                className="status-inline hide-mobile"
                title={apiConnected ? 'Connected to API' : 'Offline demo mode'}
              >
                <span
                  className={`status-dot ${apiConnected ? 'dot-green' : 'dot-amber'}`}
                  aria-hidden="true"
                />
                <span>
                  {isAuthenticatedMode
                    ? apiConnected
                      ? 'Live'
                      : 'Reconnecting'
                    : apiConnected
                      ? 'API live'
                      : 'Demo'}
                </span>
              </span>

              {authStatus === 'local_demo' && !isImpersonating && (
                <div className="role-switcher hide-mobile" title="Preview RBAC permissions across roles">
                  <label htmlFor="role-select">Role</label>
                  <select
                    id="role-select"
                    value={role}
                    onChange={(e) => setRole(e.target.value as RoleName)}
                  >
                    <option value="Admin">Admin</option>
                    <option value="Lead">Lead</option>
                    <option value="Consultant">Consultant</option>
                    <option value="Support">Support</option>
                    <option value="CJT">CJT</option>
                    <option value="ReadOnly">ReadOnly</option>
                  </select>
                </div>
              )}

              <span
                className="hide-mobile"
                style={{ fontSize: 13, color: 'var(--topbar-text)', fontWeight: 500 }}
              >
                {currentUserName} ({role})
              </span>

              {isAuthenticatedMode && (
                <button
                  type="button"
                  className="btn btn-ghost"
                  onClick={() => void logout()}
                  title="Sign out of SAMSync"
                >
                  Sign out
                </button>
              )}
            </div>
          </header>
        </div>

        <main className="page-content">
          {location.pathname !== '/studio' && !location.pathname.startsWith('/custom/') && (
            <PageOverrideBanner routePath={location.pathname} />
          )}
          <Suspense
            fallback={
              <div className="route-skeleton" aria-busy="true" aria-label="Loading page">
                <div className="skeleton-bar skeleton-title" />
                <div className="skeleton-grid">
                  <div className="skeleton-card" />
                  <div className="skeleton-card" />
                  <div className="skeleton-card" />
                </div>
              </div>
            }
          >
            <Outlet />
          </Suspense>
          <footer className="print-footer-band" aria-hidden="true">
            <SamSyncLogo tone="chrome" decorative style={{ height: 24, width: 'auto', display: 'block' }} />
            <span>Softcat SAM Operations &bull; Internal Confidential</span>
          </footer>
        </main>
      </div>

      {editorOpen && (
        <Suspense fallback={null}>
          <PageEditorDrawer
            routePath={location.pathname}
            open={editorOpen}
            onClose={() => setEditorOpen(false)}
          />
        </Suspense>
      )}
      {paletteOpen && (
        <Suspense fallback={null}>
          <CommandPalette open={paletteOpen} onClose={() => setPaletteOpen(false)} />
        </Suspense>
      )}
      {helpOpen && (
        <Suspense fallback={null}>
          <HelpDrawer open={helpOpen} onClose={() => setHelpOpen(false)} />
        </Suspense>
      )}
    </div>
  );
};
