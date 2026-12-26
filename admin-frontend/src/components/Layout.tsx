import React, { useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router-dom';
import {
  Activity,
  BookOpen,
  CalendarClock,
  Cable,
  Code2,
  Database,
  FileText,
  KeyRound,
  LogOut,
  Menu,
  Moon,
  Settings,
  ShieldCheck,
  Sun,
  Upload,
  Users,
  Workflow,
} from 'lucide-react';
import { AuthMeResponse, HealthResponse } from '../types';
import { useApiDown } from '../api/connection';
import { ConnectionBanner } from './ConnectionBanner';
import { KeptTextNotice } from './KeptTextNotice';
import { ErrorBoundary } from './ErrorBoundary';
import { useOnChange } from '../hooks/useOnChange';

interface LayoutProps {
  me: AuthMeResponse;
  health: HealthResponse | null;
  pendingRequests: number;
  onLogout: () => Promise<void>;
}

const NAV_ITEMS = [
  { to: '/', label: 'Overview', icon: ShieldCheck, end: true },
  { to: '/users', label: 'Users & Access', icon: Users },
  { to: '/api-clients', label: 'API Access', icon: KeyRound },
  { to: '/automation', label: 'Automation', icon: Workflow },
  { to: '/scheduled-jobs', label: 'Scheduled jobs', icon: CalendarClock },
  { to: '/pages', label: 'Page Studio', icon: Code2 },
  { to: '/document-studio', label: 'Document Studio', icon: FileText },
  { to: '/connections', label: 'Connections', icon: Cable },
  { to: '/import', label: 'Import', icon: Upload },
  { to: '/settings', label: 'Settings', icon: Settings },
  { to: '/database', label: 'Database', icon: Database },
  { to: '/audit', label: 'Audit Log', icon: Activity },
  { to: '/docs', label: 'Documentation', icon: BookOpen },
];

export const Layout: React.FC<LayoutProps> = ({ me, health, pendingRequests, onLogout }) => {
  const [collapsed, setCollapsed] = useState(false);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [theme, setTheme] = useState<'dark' | 'light'>(() => {
    try {
      return localStorage.getItem('samsync_theme_v2') === 'light' ? 'light' : 'dark';
    } catch {
      return 'dark';
    }
  });
  const location = useLocation();
  const apiDown = useApiDown();

  useOnChange(location.pathname, () => setMobileOpen(false));

  const toggleTheme = () => {
    const next = theme === 'dark' ? 'light' : 'dark';
    setTheme(next);
    document.documentElement.setAttribute('data-theme', next);
    try {
      localStorage.setItem('samsync_theme_v2', next);
    } catch {
      // Ignore storage error
    }
  };

  const currentTitle =
    NAV_ITEMS.find((n) => (n.end ? location.pathname === n.to : location.pathname.startsWith(n.to)))?.label ??
    'Platform Admin';

  // Screen readers announce the tab title, so it names the page (WCAG 2.4.2)
  useEffect(() => {
    document.title = `${currentTitle} — Platform Admin Console`;
  }, [currentTitle]);

  return (
    <div className="app-shell">
      {mobileOpen && <div className="sidebar-backdrop" onClick={() => setMobileOpen(false)} aria-hidden="true" />}

      <a className="skip-link" href="#main-content">Skip to content</a>

      <aside className={`sidebar ${collapsed ? 'collapsed' : ''} ${mobileOpen ? 'mobile-open' : ''}`}>
        <div className="sidebar-brand">
          <NavLink to="/" className="brand-lockup">
            <ShieldCheck size={20} strokeWidth={1.75} />
            <span className="brand-text">Platform Admin</span>
            <span className="brand-text brand-badge">CORE</span>
          </NavLink>
          <button
            type="button"
            className="btn-icon"
            onClick={() => (window.innerWidth <= 960 ? setMobileOpen(false) : setCollapsed((c) => !c))}
            aria-label="Toggle sidebar"
            aria-expanded={!collapsed}
          >
            <Menu size={16} />
          </button>
        </div>

        <nav className="nav-list" aria-label="Admin navigation">
          <div className="sidebar-group-label">Control Plane</div>
          {NAV_ITEMS.map((item) => {
            const Icon = item.icon;
            return (
              <NavLink
                key={item.to}
                to={item.to}
                end={item.end}
                className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                title={item.label}
              >
                <Icon size={16} strokeWidth={1.6} />
                <span className="nav-label">{item.label}</span>
                {item.to === '/users' && pendingRequests > 0 && (
                  <span className="nav-badge">{pendingRequests}</span>
                )}
              </NavLink>
            );
          })}
        </nav>

        <div className="sidebar-footer">
          <div>
            <strong>{me.fullName}</strong>
          </div>
          <div className="mono" style={{ fontSize: 11 }}>{me.email}</div>
          <div style={{ marginTop: 4 }}>
            <span className="pill pill-info">{me.mode === 'demo' ? 'Local Demo Mode' : 'PostgreSQL Live'}</span>
          </div>
        </div>
      </aside>

      <div className="main-area">
        <header className="topbar">
          <div className="topbar-left">
            <button
              type="button"
              className="btn-icon mobile-only"
              onClick={() => setMobileOpen(true)}
              aria-label="Open menu"
            >
              <Menu size={16} />
            </button>
            <span className="topbar-title">{currentTitle}</span>
            {health && (
              <span className={`pill ${health.status === 'Healthy' ? 'pill-green' : 'pill-amber'}`}>
                {health.status}
              </span>
            )}
          </div>

          <div className="topbar-right">
            {health?.samsyncSiteUrl && (
              <a href={health.samsyncSiteUrl} target="_blank" rel="noreferrer" className="btn btn-sm">
                Sync
              </a>
            )}
            {health?.orbitSiteUrl && (
              <a href={health.orbitSiteUrl} target="_blank" rel="noreferrer" className="btn btn-sm">
                ORBIT
              </a>
            )}
            <button
              type="button"
              className="btn btn-ghost btn-sm"
              onClick={toggleTheme}
              aria-label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} theme`}
              title={`Switch to ${theme === 'dark' ? 'light' : 'dark'} theme`}
            >
              {theme === 'dark' ? <Sun size={15} /> : <Moon size={15} />}
            </button>
            <button type="button" className="btn btn-ghost btn-sm" onClick={() => void onLogout()} title="Sign out">
              <LogOut size={15} />
              <span>Sign out</span>
            </button>
          </div>
        </header>

        <main className="page-content" id="main-content" tabIndex={-1}>
          {apiDown && <ConnectionBanner />}
          <KeptTextNotice />
          <ErrorBoundary resetKey={location.pathname}>
            <Outlet />
          </ErrorBoundary>
        </main>
      </div>
    </div>
  );
};
