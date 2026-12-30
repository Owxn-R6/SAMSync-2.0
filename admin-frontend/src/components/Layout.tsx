import React, { Suspense, useEffect, useRef, useState } from 'react';
import { Link, NavLink, Outlet, useLocation } from 'react-router-dom';
import {
  ChevronDown,
  ChevronRight,
  LogOut,
  Menu,
  Moon,
  ShieldCheck,
  Sun,
} from 'lucide-react';
import { AuthMeResponse, HealthResponse } from '../types';
import { useApiDown } from '../api/connection';
import { ConnectionBanner } from './ConnectionBanner';
import { KeptTextNotice } from './KeptTextNotice';
import { ErrorBoundary } from './ErrorBoundary';
import { useOnChange } from '../hooks/useOnChange';
import { useHashScroll } from '../hooks/useHashScroll';
import { NavSearch } from './NavSearch';
import { LockedNotice, UnlockedBar } from './LiveLock';
import { isLocked, useDataMode } from '../hooks/useDataMode';
import { GROUPS, HOME, NavPage, groupAt, pageAt } from './nav';

interface LayoutProps {
  me: AuthMeResponse;
  health: HealthResponse | null;
  pendingRequests: number;
  onLogout: () => Promise<void>;
}

const NAV_KEY = 'samsync_admin_nav';

// Issue #784: whole pages that only work on live. Database and Document Studio lock their own live parts
const LIVE_PAGES = ['/connections', '/import'];

/** The open groups and the folded sidebar, as last left in this browser. */
function savedNav(): { open: string[]; folded: boolean } {
  try {
    const saved = JSON.parse(localStorage.getItem(NAV_KEY) ?? '{}') as { open?: string[]; folded?: boolean };
    return { open: Array.isArray(saved.open) ? saved.open : [], folded: saved.folded === true };
  } catch {
    return { open: [], folded: false };
  }
}

export const Layout: React.FC<LayoutProps> = ({ me, health, pendingRequests, onLogout }) => {
  const location = useLocation();
  const [nav, setNav] = useState(() => {
    const saved = savedNav();
    const here = groupAt(location.pathname);
    return here && !saved.open.includes(here) ? { ...saved, open: [...saved.open, here] } : saved;
  });
  const searchRef = useRef<HTMLInputElement>(null);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [theme, setTheme] = useState<'dark' | 'light'>(() => {
    try {
      return localStorage.getItem('samsync_theme_v2') === 'light' ? 'light' : 'dark';
    } catch {
      return 'dark';
    }
  });
  const apiDown = useApiDown();
  const dataMode = useDataMode();
  const livePage = LIVE_PAGES.includes(pageAt(location.pathname)?.to ?? '');

  useOnChange(location.key, () => setMobileOpen(false));
  // The current page's group opens by itself
  useOnChange(location.pathname, () => {
    const here = groupAt(location.pathname);
    if (here && !nav.open.includes(here)) setNav({ ...nav, open: [...nav.open, here] });
  });
  useEffect(() => {
    try {
      localStorage.setItem(NAV_KEY, JSON.stringify(nav));
    } catch {
      // Ignore storage error
    }
  }, [nav]);
  useHashScroll();

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!(e.ctrlKey || e.metaKey) || e.key.toLowerCase() !== 'k' || document.querySelector('[aria-modal="true"]')) return;
      e.preventDefault();
      setNav((n) => ({ ...n, folded: false }));
      if (window.innerWidth <= 960) setMobileOpen(true);
      // After the sidebar is showing again
      window.setTimeout(() => searchRef.current?.focus());
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  // The narrow-window drawer is never folded to icons
  const folded = nav.folded && !mobileOpen;
  const toggleGroup = (id: string) =>
    setNav((n) => ({ ...n, open: n.open.includes(id) ? n.open.filter((g) => g !== id) : [...n.open, id] }));
  const badge = pendingRequests > 0 && (
    <Link
      to="/users?tab=requests"
      className="nav-badge"
      aria-label={`${pendingRequests} pending access request${pendingRequests === 1 ? '' : 's'}`}
    >
      {pendingRequests}
    </Link>
  );
  const navLink = ({ to, label, icon: Icon }: NavPage) => (
    <NavLink key={to} to={to} end={to === '/'} className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`} title={label}>
      <Icon size={16} strokeWidth={1.6} />
      <span className="nav-label">{label}</span>
    </NavLink>
  );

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

  const currentTitle = pageAt(location.pathname)?.label;

  // Screen readers announce the tab title, so it names the page (WCAG 2.4.2)
  useEffect(() => {
    document.title = currentTitle ? `${currentTitle} — Admin console` : 'Admin console';
  }, [currentTitle]);

  return (
    <div className="app-shell">
      {mobileOpen && <div className="sidebar-backdrop" onClick={() => setMobileOpen(false)} aria-hidden="true" />}

      <a className="skip-link" href="#main-content">Skip to content</a>

      <aside className={`sidebar ${folded ? 'collapsed' : ''} ${mobileOpen ? 'mobile-open' : ''}`}>
        <div className="sidebar-brand">
          <NavLink to="/" className="brand-lockup">
            <ShieldCheck size={20} strokeWidth={1.75} />
            <span className="brand-text">Platform Admin</span>
            <span className="brand-text brand-badge">CORE</span>
          </NavLink>
          <button
            type="button"
            className="btn-icon"
            onClick={() => (window.innerWidth <= 960 ? setMobileOpen(false) : setNav((n) => ({ ...n, folded: !n.folded })))}
            aria-label={folded ? 'Expand menu' : 'Collapse menu'}
            aria-expanded={!folded}
          >
            <Menu size={16} />
          </button>
        </div>

        <NavSearch inputRef={searchRef} />

        <nav className="nav-list" aria-label="Admin navigation">
          {navLink(HOME)}
          {GROUPS.map((group) => {
            const open = nav.open.includes(group.id);
            const Chevron = open ? ChevronDown : ChevronRight;
            const people = group.id === 'people';
            return (
              <div key={group.id} className={`nav-group nav-group-${group.id}`}>
                <div className="nav-row">
                  <button
                    type="button"
                    className="nav-group-toggle"
                    aria-expanded={folded || open}
                    aria-controls={`nav-${group.id}`}
                    onClick={() => toggleGroup(group.id)}
                  >
                    <Chevron size={13} aria-hidden="true" />
                    <span>{group.label}</span>
                  </button>
                  {people && !open && badge}
                </div>
                <div id={`nav-${group.id}`} className="nav-group-items" hidden={!folded && !open}>
                  {group.pages.map((page) =>
                    page.to === '/users' ? (
                      <div key={page.to} className="nav-row">
                        {navLink(page)}
                        {open && badge}
                      </div>
                    ) : (
                      navLink(page)
                    )
                  )}
                </div>
              </div>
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
            <span className="topbar-title">{currentTitle ?? 'Platform Admin'}</span>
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
          {dataMode === 'live' && <UnlockedBar />}
          <KeptTextNotice />
          <ErrorBoundary resetKey={location.pathname}>
            <Suspense fallback={<div style={{ color: 'var(--muted)' }}>Loading...</div>}>
              {!livePage || !isLocked(dataMode) ? <Outlet /> : dataMode === null ? <div style={{ color: 'var(--muted)' }}>Loading...</div> : <LockedNotice />}
            </Suspense>
          </ErrorBoundary>
        </main>
      </div>
    </div>
  );
};
