import React, { Suspense, lazy, useCallback, useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate, useNavigationType } from 'react-router-dom';
import {
  Activity,
  BarChart3,
  BookOpen,
  Briefcase,
  Building2,
  Calendar,
  CalendarCog,
  ClipboardCheck,
  ChevronDown,
  ChevronRight,
  FileCode2,
  FileText,
  Flame,
  HelpCircle,
  Home,
  Layers,
  Link2,
  LogOut,
  type LucideIcon,
  Menu,
  Moon,
  Package,
  Search,
  ShieldAlert,
  Sun,
  Ticket,
  Mail,
} from 'lucide-react';
import { SamSyncLogo } from './SamSyncLogo';
import { NotificationCenter } from './NotificationCenter';
import { PlatformSwitcher } from './PlatformSwitcher';
import { setOrbitSite } from './orbitLink';
import { ChangePasswordDialog } from './ChangePasswordDialog';
import { useRole } from '../auth/RoleContext';
import { useOnChange } from './useOnChange';
import { usePageContent } from '../context/PageContentContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { LoadErrorBanner } from './LoadErrorBanner';
import { reportDataMode, useDataMode } from '../api/dataMode';
import { ConnectionBanner } from './ConnectionBanner';
import { KeptTextNotice } from './KeptTextNotice';
import { ErrorBoundary } from './ErrorBoundary';
import { PageMotion } from './PageMotion';
import { NavPill } from './NavPill';
import { useApiDown } from '../api/connection';
import { useTheme } from '../context/ThemeContext';
import { useToast } from '../context/ToastContext';
import { prefetchRoute } from '../routePrefetch';
import { RoleName } from '../types';
import { PageOverrideBanner } from './PageHeaderBanner';
import { Combobox } from './Combobox';
import { PageSkeleton } from './PageSkeleton';
import { offersPage } from './pageAccess';
import { ShortcutHelp } from './ShortcutHelp';
import { goKeys, useKeyShortcuts } from '../hooks/useKeyShortcuts';

const CommandPalette = lazy(() =>
  import('./CommandPalette').then((m) => ({ default: m.CommandPalette }))
);
const HelpDrawer = lazy(() =>
  import('./HelpDrawer').then((m) => ({ default: m.HelpDrawer }))
);

interface NavItem { to: string; label: string; icon: LucideIcon; end?: boolean }

const TOP_ITEMS: NavItem[] = [
  { to: '/', label: 'Home', icon: Home, end: true },
  { to: '/accounts', label: 'Customers', icon: Building2 },
  { to: '/cases', label: 'Cases', icon: Ticket },
  { to: '/hot', label: 'HOT Customers', icon: Flame },
  { to: '/consultancy', label: 'Consultancy', icon: Briefcase },
  { to: '/documents', label: 'Documents', icon: FileText },
  { to: '/calendar', label: 'Calendar', icon: Calendar },
];

const INSIGHTS_ITEMS: NavItem[] = [
  { to: '/reporting', label: 'Reporting', icon: BarChart3 },
  { to: '/estate-health', label: 'Estate Health', icon: Activity },
  { to: '/problems', label: 'Problems', icon: Layers },
  { to: '/releases', label: 'Product Releases', icon: Package },
];

const ADMIN_ITEMS: NavItem[] = [
  { to: '/mappings', label: 'ServiceNow Mappings', icon: Link2 },
  { to: '/data-quality', label: 'Data quality', icon: ClipboardCheck },
  { to: '/mailing-list', label: 'Mailing list', icon: Mail },
  { to: '/calendar-admin', label: 'Calendar Preplanning', icon: CalendarCog },
];

// In the footer, next to Quick help
const HELP_ITEM: NavItem = { to: '/help', label: 'Help', icon: BookOpen };

const ALL_NAV_ITEMS: NavItem[] = [...TOP_ITEMS, ...INSIGHTS_ITEMS, ...ADMIN_ITEMS, HELP_ITEM];

const isOnPage = (pathname: string, to: string) => pathname === to || pathname.startsWith(`${to}/`);

// Menu layout choices only (no data), so they're kept in this browser
const COLLAPSED_KEY = 'samsync_nav_collapsed';
const GROUP_KEY = 'samsync_nav_group_';

const navLink = (item: NavItem) => {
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
};

/** A menu group that folds away. It opens itself when you land on one of its pages, and remembers how you left it */
const NavFold: React.FC<{ label: string; items: NavItem[] }> = ({ label, items }) => {
  const { pathname } = useLocation();
  const onItsPage = items.some((i) => isOnPage(pathname, i.to));
  const [open, setOpen] = useState(() => onItsPage || localStorage.getItem(GROUP_KEY + label) === '1');
  useOnChange(pathname, () => {
    if (onItsPage) setOpen(true);
  });
  // Custom pages can arrive after the menu has drawn
  useOnChange(onItsPage, () => {
    if (onItsPage) setOpen(true);
  });
  const Chevron = open ? ChevronDown : ChevronRight;
  return (
    <>
      <button
        type="button"
        className="nav-item nav-group-toggle"
        aria-expanded={open}
        title={label}
        onClick={() => {
          localStorage.setItem(GROUP_KEY + label, open ? '0' : '1');
          setOpen(!open);
        }}
      >
        <Chevron size={16} strokeWidth={1.5} aria-hidden="true" />
        <span className="nav-label">{label}</span>
      </button>
      {open && items.map(navLink)}
    </>
  );
};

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
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem(COLLAPSED_KEY) === '1');
  useEffect(() => localStorage.setItem(COLLAPSED_KEY, collapsed ? '1' : '0'), [collapsed]);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const [apiConnected, setApiConnected] = useState(isAuthenticatedMode);
  const [adminConsoleUrl, setAdminConsoleUrl] = useState<string | null>(null);
  // Issue #140: 'demo' while the admin console has SAMSync on the demo database. Null until the API has said
  const dataSource = useDataMode();
  // ORBIT's address comes from the API. Running on this PC with no API (demo), it points at ORBIT's local test server instead
  const [orbitUrl, setOrbitUrl] = useState<string | null>(
    import.meta.env.DEV ? 'http://localhost:8797/northstar/index.html' : null
  );
  // Pages that link to one customer in ORBIT (the account page) read it from here
  useEffect(() => setOrbitSite(orbitUrl), [orbitUrl]);
  const [passwordOpen, setPasswordOpen] = useState(false);
  const [paletteOpen, setPaletteOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  const [shortcutsOpen, setShortcutsOpen] = useState(false);
  const openShortcuts = useCallback(() => setShortcutsOpen(true), []);
  const [stoppingImpersonation, setStoppingImpersonation] = useState(false);
  const { customPages, getOverride } = usePageContent();
  const { loading, loadError, retryLoad, accounts, projects, documents, cases } = useSamSyncData();
  const apiDown = useApiDown() && isAuthenticatedMode;
  const { theme, toggleTheme } = useTheme();
  const { showToast } = useToast();
  const panelFailed = () => showToast("That didn't open. Reload the page and try again.", 'error');
  const location = useLocation();
  const navigate = useNavigate();
  const navigationType = useNavigationType();
  const canManageUsers = can('users:manage');

  useKeyShortcuts(can, navigate, openShortcuts);
  useOnChange(location.pathname, () => setMobileNavOpen(false));
  useOnChange(isAuthenticatedMode, () => {
    if (isAuthenticatedMode) setApiConnected(true);
  });

  useEffect(() => {
    let cancelled = false;
    const checkHealth = () => {
      if (document.visibilityState === 'hidden') return;
      fetch('/api/health')
        .then(async (r) => {
          if (cancelled) return;
          setApiConnected(r.ok);
          if (r.ok) {
            const data = (await r.json().catch(() => null)) as {
              adminConsoleUrl?: string | null;
              orbitUrl?: string | null;
              dataSource?: string;
            } | null;
            if (!cancelled) reportDataMode(data?.dataSource);
            if (!cancelled && data && typeof data.adminConsoleUrl === 'string' && data.adminConsoleUrl) {
              setAdminConsoleUrl(data.adminConsoleUrl);
            }
            if (!cancelled && data && typeof data.orbitUrl === 'string' && data.orbitUrl) {
              setOrbitUrl(data.orbitUrl);
            }
          }
        })
        .catch(() => {
          if (!cancelled) setApiConnected(false);
        });
    };

    checkHealth();

    // Issue #784: a live/demo switch shows within about 10 seconds, and as soon as a hidden tab is looked at again
    const intervalId = window.setInterval(checkHealth, 10_000);
    document.addEventListener('visibilitychange', checkHealth);
    const onOnline = () => checkHealth();
    const onOffline = () => setApiConnected(false);
    window.addEventListener('online', onOnline);
    window.addEventListener('offline', onOffline);

    return () => {
      cancelled = true;
      window.clearInterval(intervalId);
      document.removeEventListener('visibilitychange', checkHealth);
      window.removeEventListener('online', onOnline);
      window.removeEventListener('offline', onOffline);
    };
  }, [isAuthenticatedMode]);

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

  const currentNav = ALL_NAV_ITEMS.find((n) => isOnPage(location.pathname, n.to));
  const currentCustom = customPages.find((p) => `/custom/${p.slug}` === location.pathname);
  const override = getOverride(location.pathname);

  const pageTitle = override?.title || currentCustom?.title || currentNav?.label || 'Sync';

  // The browser tab names the record on its own page, when it's one of the loaded ones
  const [, section, recordId] = location.pathname.split('/');
  const recordName = !recordId
    ? undefined
    : section === 'accounts'
      ? accounts?.find((a) => a.id === recordId)?.name
      : section === 'consultancy'
        ? projects?.find((p) => p.id === recordId)?.projectName
        : section === 'documents'
          ? documents?.find((d) => d.id === recordId)?.documentName
          : section === 'cases'
            ? cases?.find((c) => c.id === recordId)?.caseNumber
            : undefined;
  const tabTitle = override?.title || recordName || pageTitle;

  // Screen readers announce the tab title, so it names the page (WCAG 2.4.2)
  useEffect(() => {
    document.title = tabTitle === 'Sync' ? 'Sync — Softcat SAM Operations' : `${tabTitle} — Sync`;
  }, [tabTitle]);

  // Up to two letters for the round badge by your name at the bottom of the menu
  const initials =
    (currentUserName || '?')
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((w) => w[0]?.toUpperCase() ?? '')
      .join('') || '?';

  const handleStopImpersonation = async () => {
    if (stoppingImpersonation) return;
    setStoppingImpersonation(true);
    try {
      await stopImpersonation();
      showToast('Impersonation session ended. Returned to Admin account.');
      navigate('/');
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to stop impersonation.', 'error');
    } finally {
      setStoppingImpersonation(false);
    }
  };

  const adminItems = [
    ...ADMIN_ITEMS.filter((i) => offersPage(can, i.to)),
    ...customPages.map((cp) => ({ to: `/custom/${cp.slug}`, label: cp.title, icon: FileCode2 })),
  ];

  return (
    <div className="app-shell">
      {mobileNavOpen && (
        <div
          className="sidebar-backdrop"
          aria-hidden="true"
          onClick={() => setMobileNavOpen(false)}
        />
      )}

      <a className="skip-link" href="#main-content">Skip to content</a>

      <aside
        className={`sidebar ${collapsed ? 'collapsed' : ''} ${mobileNavOpen ? 'mobile-open' : ''}`}
        aria-label="Sidebar"
        // Picking anything closes the phone drawer, including the page you are already on
        onClick={(e) => {
          const picked = (e.target as HTMLElement).closest('a, .nav-item, .sidebar-search, .sidebar-me-btn');
          // Unfolding a group isn't picking anything
          if (picked && !picked.classList.contains('nav-group-toggle')) {
            setMobileNavOpen(false);
          }
        }}
      >
        {/* No top bar: everything that was in it now lives in this menu, the way ORBIT does it */}
        <div className="sidebar-brand">
          {/* The logo switches between SAMSync and ORBIT, which share one sign-in */}
          <PlatformSwitcher orbitUrl={orbitUrl} adminConsoleUrl={canManageUsers ? adminConsoleUrl : null} />
          <div className="sidebar-brand-actions">
            <NotificationCenter apiConnected={apiConnected} />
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
        </div>

        <button
          type="button"
          className="sidebar-search"
          onClick={() => setPaletteOpen(true)}
          title="Search (Ctrl+K)"
        >
          <Search size={16} strokeWidth={1.5} aria-hidden="true" />
          <span className="nav-label">Search</span>
          <span className="kbd nav-label">Ctrl K</span>
        </button>

        <nav className="nav-list" aria-label="Main navigation">
          {TOP_ITEMS.map(navLink)}
          <NavFold label="Insights" items={INSIGHTS_ITEMS} />
          {adminItems.length > 0 && <NavFold label="Admin" items={adminItems} />}
          <NavPill />
        </nav>

        <div className="sidebar-footer">
          {navLink(HELP_ITEM)}
          <button
            type="button"
            className="nav-item"
            onClick={() => setHelpOpen(true)}
            title="Shortcuts & Glossary"
          >
            <HelpCircle size={16} strokeWidth={1.5} aria-hidden="true" />
            <span className="nav-label">Quick help</span>
            <span
              className="status-inline nav-label sidebar-live"
              title={dataSource === 'demo' ? 'Demo data' : apiConnected && !dataSource ? 'Checking' : apiConnected ? 'Connected to API' : 'Offline demo mode'}
            >
              <span className={`status-dot ${apiConnected && dataSource === 'live' ? 'dot-green' : 'dot-amber'}`} aria-hidden="true" />
              <span>
                {dataSource === 'demo'
                  ? 'Demo'
                  : apiConnected && !dataSource
                  ? 'Checking'
                  : isAuthenticatedMode
                  ? apiConnected
                    ? 'Live'
                    : 'Reconnecting'
                  : apiConnected
                    ? 'API live'
                    : 'Demo'}
              </span>
            </span>
          </button>

          {authStatus === 'local_demo' && !isImpersonating && !collapsed && (
            <div className="role-switcher" title="Preview RBAC permissions across roles">
              <label htmlFor="role-select">Role</label>
              <Combobox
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
              </Combobox>
            </div>
          )}

          {/* Light and dark side by side, like ORBIT. The selected one is filled in */}
          <div className="theme-switch" role="group" aria-label="Colour mode">
            <button
              type="button"
              className={theme === 'light' ? 'on' : ''}
              aria-pressed={theme === 'light'}
              onClick={() => theme !== 'light' && toggleTheme()}
              title="Light mode"
            >
              <Sun size={14} strokeWidth={1.5} aria-hidden="true" />
              <span className="nav-label">Light</span>
            </button>
            <button
              type="button"
              className={theme === 'dark' ? 'on' : ''}
              aria-pressed={theme === 'dark'}
              onClick={() => theme !== 'dark' && toggleTheme()}
              title="Dark mode"
            >
              <Moon size={14} strokeWidth={1.5} aria-hidden="true" />
              <span className="nav-label">Dark</span>
            </button>
          </div>

          <div className="sidebar-me">
            {/* Click your name to change your password (one password for SAMSync and ORBIT). Not while viewing as somebody else */}
            <button
              type="button"
              className="sidebar-me-btn"
              onClick={() => setPasswordOpen(true)}
              disabled={isImpersonating}
              title={isImpersonating ? currentUserName : 'Change your password'}
            >
              <span className="me-avatar" aria-hidden="true">{initials}</span>
              <span className="me-text nav-label">
                <b>{currentUserName}</b>
                <small>{role}</small>
              </span>
            </button>
            {isAuthenticatedMode && (
              <button
                type="button"
                className="btn-icon nav-label"
                onClick={() => void logout()}
                aria-label="Sign out of Sync"
                title="Sign out of Sync"
              >
                <LogOut size={16} strokeWidth={1.5} aria-hidden="true" />
              </button>
            )}
          </div>
        </div>
      </aside>

      <div className="main-area">
        {/* Phones and narrow windows only: a slim bar to open the menu, since the menu slides away there */}
        <div className="mobile-bar">
          <button
            type="button"
            className="btn btn-ghost"
            onClick={() => setMobileNavOpen(true)}
            aria-label="Open navigation menu"
            title="Menu"
          >
            <Menu size={16} strokeWidth={1.5} aria-hidden="true" />
          </button>
          <span className="mobile-bar-title">{pageTitle}</span>
          <button
            type="button"
            className="btn btn-ghost"
            onClick={() => setPaletteOpen(true)}
            aria-label="Open quick jump search"
            title="Search"
          >
            <Search size={16} strokeWidth={1.5} aria-hidden="true" />
          </button>
        </div>

        {/* The page sits in one big rounded panel, like ORBIT */}
        <div className="workspace-canvas">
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

          {dataSource === 'demo' && (
            <div className="demo-data-banner" role="status">
              Demo data: every customer here is made up. Nothing you see or change is live.
            </div>
          )}

          {/* Issue #784: no lock button here. Only the admin console's database login may change the switch */}
          {dataSource === 'live' && isAuthenticatedMode && (
            <div className="live-data-notice" role="status">
              Live data is unlocked
              {canManageUsers && adminConsoleUrl && (
                <a href={`${adminConsoleUrl.replace(/\/?$/, '/')}settings#data-mode`} target="_blank" rel="noreferrer">
                  Lock it in the Admin console
                </a>
              )}
            </div>
          )}

          <main className="page-content" id="main-content" tabIndex={-1}>
            {!location.pathname.startsWith('/custom/') && (
              <PageOverrideBanner routePath={location.pathname} />
            )}
            {apiDown && <ConnectionBanner />}
            <KeptTextNotice />
            {loadError && !apiDown && <LoadErrorBanner kind={loadError} onRetry={retryLoad} />}
            {loading ? (
              <PageSkeleton />
            ) : (
              <ErrorBoundary resetKey={location.pathname}>
                <Suspense fallback={<PageSkeleton />}>
                  <PageMotion path={location.pathname} visit={location.key} back={navigationType === 'POP'}>
                    <Outlet />
                  </PageMotion>
                </Suspense>
              </ErrorBoundary>
            )}
            <footer className="print-footer-band" aria-hidden="true">
              <SamSyncLogo tone="chrome" decorative style={{ height: 24, width: 'auto', display: 'block' }} />
              <span>Softcat SAM Operations &bull; Internal Confidential</span>
            </footer>
          </main>
        </div>
      </div>

      {/* Issue #703: a panel that can't load must not take the page with it */}
      {paletteOpen && (
        <ErrorBoundary fallback={null} onError={panelFailed}>
          <Suspense fallback={null}>
            <CommandPalette onClose={() => setPaletteOpen(false)} />
          </Suspense>
        </ErrorBoundary>
      )}
      {passwordOpen && <ChangePasswordDialog onClose={() => setPasswordOpen(false)} />}
      {helpOpen && (
        <ErrorBoundary fallback={null} onError={panelFailed}>
          <Suspense fallback={null}>
            <HelpDrawer open={helpOpen} onClose={() => setHelpOpen(false)} onShortcuts={openShortcuts} />
          </Suspense>
        </ErrorBoundary>
      )}
      {shortcutsOpen && (
        <ShortcutHelp
          pages={goKeys(can).map(([letter, to]) => ({ letter, label: ALL_NAV_ITEMS.find((n) => n.to === to)!.label }))}
          onClose={() => setShortcutsOpen(false)}
        />
      )}
    </div>
  );
};
