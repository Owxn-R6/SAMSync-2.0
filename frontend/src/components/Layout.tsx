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

const NAV_ITEMS = [
  { to: '/', label: 'HomePage', icon: Home, end: true },
  { to: '/accounts', label: 'Accounts', icon: Building2 },
  { to: '/consultancy', label: 'Consultancy', icon: Briefcase },
  { to: '/tasks', label: 'Consultancy Tasks', icon: CheckSquare },
  { to: '/documents', label: 'Documents', icon: FileText },
  { to: '/servers', label: 'Server Overview', icon: Activity },
  { to: '/reporting', label: 'Reporting', icon: BarChart3 },
  { to: '/bugs-features', label: 'Bugs & Features', icon: Bug },
  { to: '/cases', label: 'Cases', icon: Ticket },
  { to: '/mappings', label: 'SN Account Mappings', icon: Link2 },
  { to: '/users', label: 'Users & RBAC', icon: Users },
];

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

  const currentNav = NAV_ITEMS.find((n) =>
    n.end ? location.pathname === n.to : location.pathname.startsWith(n.to)
  );
  const currentCustom = customPages.find((p) => `/custom/${p.slug}` === location.pathname);
  const override = getOverride(location.pathname);

  const pageTitle =
    override?.title ||
    currentCustom?.title ||
    (location.pathname === '/studio' ? 'Page Studio' : currentNav?.label ?? 'SAMSync 2.0');

  const canEditCurrentPage = can('pages:edit') && location.pathname !== '/studio';

  return (
    <div className="app-shell">
      <aside className={`sidebar ${collapsed ? 'collapsed' : ''}`}>
        <div className="sidebar-brand">
          <div className="brand-mark">
            <div className="brand-icon">S</div>
            <div className="brand-text">
              <div className="brand-title">SAMSync 2.0</div>
              <div className="brand-sub">Softcat SAM Workspace</div>
            </div>
          </div>
          <button
            className="btn-icon"
            onClick={() => setCollapsed((c) => !c)}
            title="Toggle navigation"
          >
            <Menu size={18} />
          </button>
        </div>

        <div className="sidebar-group-label">Core (new_SAMSync)</div>
        <nav className="nav-list">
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
                <Icon size={17} />
                <span className="nav-label">{item.label}</span>
              </NavLink>
            );
          })}

          {customPages.length > 0 && (
            <>
              <div className="sidebar-group-label" style={{ paddingLeft: 8 }}>
                Custom Pages
              </div>
              {customPages.map((cp) => (
                <NavLink
                  key={cp.slug}
                  to={`/custom/${cp.slug}`}
                  className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                  title={cp.title}
                >
                  <FileCode2 size={17} />
                  <span className="nav-label">{cp.title}</span>
                </NavLink>
              ))}
            </>
          )}

          {can('pages:edit') && (
            <>
              <div className="sidebar-group-label" style={{ paddingLeft: 8 }}>
                Administration
              </div>
              <NavLink
                to="/studio"
                className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
                title="Page Studio"
              >
                <Code2 size={17} />
                <span className="nav-label">Page Studio</span>
              </NavLink>
            </>
          )}
        </nav>

        <div className="sidebar-footer">
          {!collapsed && (
            <>
              <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 4 }}>
                <ShieldCheck size={14} color="#34d399" />
                <span>20&ndash;40 Internal Users</span>
              </div>
              <div>Softcat Purple &bull; Local v2.0</div>
            </>
          )}
        </div>
      </aside>

      <div className="main-area">
        <header className="topbar">
          <div className="topbar-left">
            <h1 className="topbar-title">{pageTitle}</h1>
          </div>

          <div className="topbar-right">
            <button
              className="btn"
              onClick={toggleTheme}
              title={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
            >
              {theme === 'light' ? <Moon size={14} /> : <Sun size={14} />}
              {theme === 'light' ? 'Dark Mode' : 'Light Mode'}
            </button>

            {canEditCurrentPage && (
              <button
                className="btn"
                onClick={() => setEditorOpen(true)}
                title="Edit this page HTML/CSS in the browser"
              >
                <Pencil size={14} /> Edit This Page
              </button>
            )}

            <span className={`mode-pill ${apiConnected ? 'live' : ''}`}>
              {apiConnected ? 'API Connected (.NET 8)' : 'Local Demo Mode'}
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
