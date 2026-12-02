import React, { useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router-dom';
import {
  Activity,
  BarChart3,
  Briefcase,
  Bug,
  Building2,
  CheckSquare,
  Code2,
  FileCode2,
  FileText,
  Home,
  Link2,
  type LucideIcon,
  Menu,
  Moon,
  Pencil,
  ShieldCheck,
  Sun,
  Ticket,
  Users,
} from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { usePageContent } from '../context/PageContentContext';
import { useTheme } from '../context/ThemeContext';
import { RoleName } from '../types';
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
      { to: '/users', label: 'Users & RBAC', icon: Users },
    ],
  },
];

const ALL_NAV_ITEMS = NAV_GROUPS.flatMap((g) => g.items);

export const Layout: React.FC = () => {
  const [collapsed, setCollapsed] = useState(false);
  const [apiConnected, setApiConnected] = useState(false);
  const [editorOpen, setEditorOpen] = useState(false);
  const { role, setRole, currentUserName, can } = useRole();
  const { customPages, getOverride } = usePageContent();
  const { theme, toggleTheme } = useTheme();
  const location = useLocation();

  useEffect(() => {
    fetch('/api/health')
      .then((r) => setApiConnected(r.ok))
      .catch(() => setApiConnected(false));
  }, [location.pathname]);

  const currentNav = ALL_NAV_ITEMS.find((n) =>
    n.end ? location.pathname === n.to : location.pathname.startsWith(n.to)
  );
  const currentCustom = customPages.find((p) => `/custom/${p.slug}` === location.pathname);
  const override = getOverride(location.pathname);

  const pageTitle =
    override?.title ||
    currentCustom?.title ||
    (location.pathname === '/studio' ? 'Page Studio' : currentNav?.label ?? 'SAMSync');

  const canEditCurrentPage = can('pages:edit') && location.pathname !== '/studio';

  return (
    <div className="app-shell">
      <aside className={`sidebar ${collapsed ? 'collapsed' : ''}`} aria-label="Main navigation">
        <div className="sidebar-brand">
          <div className="brand-mark">
            <div className="brand-icon" aria-hidden="true">S</div>
            <div className="brand-text">
              <div className="brand-title">SAMSync</div>
              <div className="brand-sub">Softcat SAM Workspace</div>
            </div>
          </div>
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

          {can('pages:edit') && (
            <>
              <div className="sidebar-group-label">Administration</div>
              <NavLink
                to="/studio"
                className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                title="Page Studio"
              >
                <Code2 size={17} aria-hidden="true" />
                <span className="nav-label">Page Studio</span>
              </NavLink>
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
              <div>Softcat Internal Workspace</div>
            </>
          )}
        </div>
      </aside>

      <div className="main-area">
        <header className="topbar">
          <div className="topbar-left">
            <span className="topbar-title">{pageTitle}</span>
          </div>

          <div className="topbar-right">
            <button
              type="button"
              className="btn"
              onClick={toggleTheme}
              aria-label={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
              title={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
            >
              {theme === 'light' ? <Moon size={14} aria-hidden="true" /> : <Sun size={14} aria-hidden="true" />}
              {theme === 'light' ? 'Dark Mode' : 'Light Mode'}
            </button>

            {canEditCurrentPage && (
              <button
                type="button"
                className="btn"
                onClick={() => setEditorOpen(true)}
                title="Edit this page HTML/CSS in the browser"
              >
                <Pencil size={14} aria-hidden="true" /> Edit This Page
              </button>
            )}

            <span className={`mode-pill ${apiConnected ? 'live' : ''}`}>
              {apiConnected ? 'API Connected' : 'Local Demo Mode'}
            </span>

            <div className="role-switcher" title="Preview RBAC permissions across roles">
              <label htmlFor="role-select">Role:</label>
              <select
                id="role-select"
                value={role}
                onChange={(e) => setRole(e.target.value as RoleName)}
              >
                <option value="Admin">Admin</option>
                <option value="Consultant">Consultant</option>
                <option value="Support">Support</option>
                <option value="CJT">CJT</option>
                <option value="ReadOnly">ReadOnly</option>
              </select>
            </div>

            <span style={{ fontSize: 12.5, color: 'var(--muted)', fontWeight: 600 }}>
              {currentUserName}
            </span>
          </div>
        </header>

        <main className="page-content">
          {location.pathname !== '/studio' && !location.pathname.startsWith('/custom/') && (
            <PageOverrideBanner routePath={location.pathname} />
          )}
          <Outlet />
        </main>
      </div>

      <PageEditorDrawer
        routePath={location.pathname}
        open={editorOpen}
        onClose={() => setEditorOpen(false)}
      />
    </div>
  );
};
