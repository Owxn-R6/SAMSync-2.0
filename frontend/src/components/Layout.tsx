import React, { useEffect, useState } from 'react';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import {
  Activity,
  BarChart3,
  Bell,
  Briefcase,
  Bug,
  Building2,
  CheckSquare,
  Code2,
  FileCode2,
  FileText,
  HelpCircle,
  Home,
  Link2,
  type LucideIcon,
  Menu,
  Moon,
  Pencil,
  Search,
  ShieldAlert,
  ShieldCheck,
  Sun,
  Ticket,
  Users,
} from 'lucide-react';
import samSyncLogo from '../assets/samsync-logo.png';
import { useRole } from '../auth/RoleContext';
import { usePageContent } from '../context/PageContentContext';
import { useTheme } from '../context/ThemeContext';
import { useToast } from '../context/ToastContext';
import { AccessRequestsResponse, RoleName } from '../types';
import { CommandPalette } from './CommandPalette';
import { HelpDrawer } from './HelpDrawer';
import { PageEditorDrawer, PageOverrideBanner } from './PageHeaderBanner';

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
  const [collapsed, setCollapsed] = useState(false);
  const [apiConnected, setApiConnected] = useState(false);
  const [editorOpen, setEditorOpen] = useState(false);
  const [paletteOpen, setPaletteOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  const [adminAlertCount, setAdminAlertCount] = useState(0);
  const [stoppingImpersonation, setStoppingImpersonation] = useState(false);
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
  const { customPages, getOverride } = usePageContent();
  const { theme, toggleTheme } = useTheme();
  const { showToast } = useToast();
  const location = useLocation();
  const navigate = useNavigate();
  const canManageUsers = can('users:manage');
  const canEditPages = can('pages:edit');

  useEffect(() => {
    fetch('/api/health')
      .then((r) => setApiConnected(r.ok))
      .catch(() => setApiConnected(false));
  }, [location.pathname]);

  useEffect(() => {
    if (!canManageUsers || !isAuthenticatedMode) {
      setAdminAlertCount(0);
      return;
    }

    let cancelled = false;
    const refreshAlerts = async () => {
      try {
        const res = await fetch('/api/auth/access-requests', { credentials: 'include' });
        if (!res.ok || cancelled) return;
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
    window.addEventListener('samsync:access-requests-updated', onUpdated);
    return () => {
      cancelled = true;
      window.removeEventListener('samsync:access-requests-updated', onUpdated);
    };
  }, [canManageUsers, isAuthenticatedMode, location.pathname]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setPaletteOpen((prev) => !prev);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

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
      : location.pathname === '/users'
        ? 'User Management'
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
      <aside className={`sidebar ${collapsed ? 'collapsed' : ''}`} aria-label="Main navigation">
        <div className="sidebar-brand">
          <Link to="/" className="brand-mark" aria-label="SAMSync Home">
            <img src={samSyncLogo} alt="SAMSync" className="brand-logo" />
          </Link>
          <button
            type="button"
            className="btn-icon"
            onClick={() => setCollapsed((c) => !c)}
            aria-label={collapsed ? 'Expand sidebar navigation' : 'Collapse sidebar navigation'}
            aria-expanded={!collapsed}
            title={collapsed ? 'Expand navigation' : 'Collapse navigation'}
          >
            <Menu size={18} aria-hidden="true" />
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
                  >
                    <Icon size={17} aria-hidden="true" />
                    <span className="nav-label">{item.label}</span>
                  </NavLink>
                );
              })}
            </React.Fragment>
          ))}

          {customPages.length > 0 && (
            <>
              <div className="sidebar-group-label">Custom Pages</div>
              {customPages.map((cp) => (
                <NavLink
                  key={cp.slug}
                  to={`/custom/${cp.slug}`}
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title={cp.title}
                >
                  <FileCode2 size={17} aria-hidden="true" />
                  <span className="nav-label">{cp.title}</span>
                </NavLink>
              ))}
            </>
          )}

          {(canManageUsers || canEditPages) && (
            <>
              <div className="sidebar-group-label">Administration</div>
              {canManageUsers && (
                <NavLink
                  to="/users"
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title="User Management"
                >
                  <Users size={17} aria-hidden="true" />
                  <span className="nav-label">User Management</span>
                  {adminAlertCount > 0 && (
                    <span className="nav-badge" aria-label={`${adminAlertCount} pending admin alerts`}>
                      {adminAlertCount}
                    </span>
                  )}
                </NavLink>
              )}
              {canEditPages && (
                <NavLink
                  to="/studio"
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title="Page Studio"
                >
                  <Code2 size={17} aria-hidden="true" />
                  <span className="nav-label">Page Studio</span>
                </NavLink>
              )}
            </>
          )}
        </nav>

        <div className="sidebar-footer">
          {!collapsed && (
            <>
              <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 4 }}>
                <ShieldCheck size={14} color="#34d399" aria-hidden="true" />
                <span>20&ndash;40 Internal Users</span>
              </div>
              <div>Softcat Internal Infrastructure</div>
            </>
          )}
        </div>
      </aside>

      <div className="main-area">
        <div className="topbar-sticky-wrap">
          {isImpersonating && impersonation && (
            <div className="impersonation-banner" role="status" aria-live="polite">
              <div className="impersonation-banner-text">
                <ShieldAlert size={16} aria-hidden="true" />
                <span>
                  Impersonating <strong>{currentUserName}</strong> ({role}) &bull; Admin session:{' '}
                  <strong>{impersonation.impersonatedByFullName}</strong> ({impersonation.impersonatedByEmail})
                </span>
              </div>
              <button
                type="button"
                className="btn btn-primary"
                disabled={stoppingImpersonation}
                onClick={() => void handleStopImpersonation()}
              >
                {stoppingImpersonation ? 'Stopping...' : 'Stop Impersonation'}
              </button>
            </div>
          )}
          <header className="topbar">
          <div className="topbar-left">
            <span className="topbar-title">{pageTitle}</span>
            <button
              type="button"
              className="btn"
              style={{ padding: '5px 10px', fontSize: 12.5 }}
              onClick={() => setPaletteOpen(true)}
              aria-label="Open quick jump search (Ctrl+K)"
            >
              <Search size={13} aria-hidden="true" />
              <span>Quick Jump</span>
              <span className="kbd">Ctrl+K</span>
            </button>
          </div>

          <div className="topbar-right">
            {canManageUsers && isAuthenticatedMode && adminAlertCount > 0 && (
              <Link
                to="/users"
                className="topbar-alert-pill"
                title="Review pending access requests and password reset alerts"
              >
                <Bell size={13} aria-hidden="true" />
                <span>
                  {adminAlertCount} Access {adminAlertCount === 1 ? 'Alert' : 'Alerts'}
                </span>
              </Link>
            )}

            <button
              type="button"
              className="btn"
              onClick={() => setHelpOpen(true)}
              aria-label="Open keyboard shortcuts and SAM glossary"
              title="Shortcuts & Glossary"
            >
              <HelpCircle size={14} aria-hidden="true" /> Help
            </button>

            <button
              type="button"
              className="btn"
              onClick={toggleTheme}
              aria-label={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
              title={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
            >
              <span
                className={`theme-swatch ${theme === 'light' ? 'dark-plum' : 'light-mode'}`}
                aria-hidden="true"
              />
              {theme === 'light' ? <Moon size={14} aria-hidden="true" /> : <Sun size={14} aria-hidden="true" />}
              {theme === 'light' ? 'Dark' : 'Light'}
            </button>

            {canEditCurrentPage && (
              <button
                type="button"
                className="btn"
                onClick={() => setEditorOpen(true)}
                title="Edit this page HTML/CSS in the browser"
              >
                <Pencil size={14} aria-hidden="true" /> Edit Page
              </button>
            )}

            <span className={`mode-pill ${apiConnected ? 'live' : ''}`}>
              {isAuthenticatedMode
                ? apiConnected
                  ? 'Signed In'
                  : 'API Reconnecting'
                : apiConnected
                  ? 'API Live'
                  : 'Demo Mode'}
            </span>

            {authStatus === 'local_demo' && !isImpersonating && (
              <div className="role-switcher" title="Preview RBAC permissions across roles">
                <label htmlFor="role-select">Role:</label>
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

            <span style={{ fontSize: 12.5, color: 'var(--muted)', fontWeight: 600 }}>
              {currentUserName} ({role})
            </span>

            {isAuthenticatedMode && (
              <button
                type="button"
                className="btn"
                onClick={() => void logout()}
                title="Sign out of SAMSync"
              >
                Sign Out
              </button>
            )}
          </div>
        </header>
        </div>

        <main className="page-content">
          {location.pathname !== '/studio' && !location.pathname.startsWith('/custom/') && (
            <PageOverrideBanner routePath={location.pathname} />
          )}
          <Outlet />
          <footer className="print-footer-band" aria-hidden="true">
            <img src={samSyncLogo} alt="SAMSync" style={{ height: 24, width: 'auto' }} />
            <span>Softcat SAM Operations &bull; Internal Confidential</span>
          </footer>
        </main>
      </div>

      <PageEditorDrawer
        routePath={location.pathname}
        open={editorOpen}
        onClose={() => setEditorOpen(false)}
      />
      <CommandPalette open={paletteOpen} onClose={() => setPaletteOpen(false)} />
      <HelpDrawer open={helpOpen} onClose={() => setHelpOpen(false)} />
    </div>
  );
};
