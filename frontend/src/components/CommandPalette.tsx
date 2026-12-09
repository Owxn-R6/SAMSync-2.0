import React, { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import {
  Activity,
  Briefcase,
  Building2,
  Compass,
  FileText,
  Search,
  Ticket,
  Users,
  X,
} from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';

interface CommandPaletteProps {
  open: boolean;
  onClose: () => void;
}

interface PaletteEntry {
  id: string;
  label: string;
  subtitle: string;
  category: string;
  to: string;
  icon: React.ReactNode;
}

const ROUTE_ENTRIES: PaletteEntry[] = [
  { id: 'nav-home', label: 'Home — Daily Triage Cockpit', subtitle: 'Overview & urgent exceptions', category: 'Navigate', to: '/', icon: <Compass size={15} /> },
  { id: 'nav-accounts', label: 'Accounts', subtitle: 'CRM customer records', category: 'Navigate', to: '/accounts', icon: <Building2 size={15} /> },
  { id: 'nav-consultancy', label: 'Consultancy Projects', subtitle: 'Delivery & order pipeline', category: 'Navigate', to: '/consultancy', icon: <Briefcase size={15} /> },
  { id: 'nav-tasks', label: 'Consultancy Tasks', subtitle: 'Project delivery tasks', category: 'Navigate', to: '/tasks', icon: <Compass size={15} /> },
  { id: 'nav-docs', label: 'Documents', subtitle: 'Healthchecks & Buildsheets', category: 'Navigate', to: '/documents', icon: <FileText size={15} /> },
  { id: 'nav-servers', label: 'Server Overview', subtitle: 'Hosted server telemetry', category: 'Navigate', to: '/servers', icon: <Activity size={15} /> },
  { id: 'nav-reporting', label: 'Reporting', subtitle: 'Joined renewal exposure report', category: 'Navigate', to: '/reporting', icon: <Compass size={15} /> },
  { id: 'nav-cases', label: 'Support Cases', subtitle: 'Active and closed tickets', category: 'Navigate', to: '/cases', icon: <Ticket size={15} /> },
  { id: 'nav-mappings', label: 'ServiceNow Mappings', subtitle: 'Account ID reconciliation', category: 'Navigate', to: '/mappings', icon: <Compass size={15} /> },
];

export const CommandPalette: React.FC<CommandPaletteProps> = ({ open, onClose }) => {
  const { accounts, projects, documents, cases, servers } = useSamSyncData();
  const { can } = useRole();
  const canManageUsers = can('users:manage');
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);

  const allEntries = useMemo<PaletteEntry[]>(() => {
    const adminItems: PaletteEntry[] = canManageUsers
      ? [
          {
            id: 'nav-users',
            label: 'User Management',
            subtitle: 'Add/edit users, RBAC matrix, and impersonation',
            category: 'Administration',
            to: '/users',
            icon: <Users size={15} />,
          },
        ]
      : [];
    const accItems: PaletteEntry[] = accounts.map((a) => ({
      id: `acc-${a.id}`,
      label: a.name,
      subtitle: `${a.platform} • ${a.platformLocation}`,
      category: a.isHotCustomer ? 'HOT Account' : 'Account',
      to: `/accounts/${a.id}`,
      icon: <Building2 size={15} />,
    }));
    const prjItems: PaletteEntry[] = projects.map((p) => ({
      id: `prj-${p.id}`,
      label: p.projectName,
      subtitle: `${p.accountName} • ${p.status}`,
      category: 'Project',
      to: `/consultancy/${p.id}`,
      icon: <Briefcase size={15} />,
    }));
    const docItems: PaletteEntry[] = documents.map((d) => ({
      id: `doc-${d.id}`,
      label: d.documentName,
      subtitle: `${d.accountName} • ${d.format}`,
      category: 'Document',
      to: `/documents/${d.id}`,
      icon: <FileText size={15} />,
    }));
    const caseItems: PaletteEntry[] = cases.map((c) => ({
      id: `cas-${c.id}`,
      label: `${c.caseNumber} — ${c.shortDescription}`,
      subtitle: `${c.accountName} • ${c.priority}`,
      category: 'Case',
      to: `/cases/${c.id}`,
      icon: <Ticket size={15} />,
    }));
    const srvItems: PaletteEntry[] = servers.map((s) => ({
      id: `srv-${s.id}`,
      label: s.serverName,
      subtitle: `${s.accountName} • ${s.purpose}`,
      category: 'Server',
      to: '/servers',
      icon: <Activity size={15} />,
    }));

    return [...accItems, ...prjItems, ...docItems, ...caseItems, ...srvItems, ...ROUTE_ENTRIES, ...adminItems];
  }, [accounts, projects, documents, cases, servers, canManageUsers]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return allEntries.slice(0, 10);
    return allEntries
      .filter(
        (item) =>
          item.label.toLowerCase().includes(q) ||
          item.subtitle.toLowerCase().includes(q) ||
          item.category.toLowerCase().includes(q)
      )
      .slice(0, 12);
  }, [allEntries, query]);

  useEffect(() => {
    if (open) {
      setQuery('');
      setActiveIndex(0);
    }
  }, [open]);

  useEffect(() => {
    setActiveIndex(0);
  }, [query]);

  if (!open) return null;

  const choose = (entry: PaletteEntry) => {
    navigate(entry.to);
    onClose();
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      onClose();
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      setActiveIndex((i) => (filtered.length === 0 ? 0 : (i + 1) % filtered.length));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setActiveIndex((i) =>
        filtered.length === 0 ? 0 : (i - 1 + filtered.length) % filtered.length
      );
    } else if (e.key === 'Enter' && filtered[activeIndex]) {
      e.preventDefault();
      choose(filtered[activeIndex]);
    }
  };

  return (
    <div className="overlay-center" onClick={onClose}>
      <div
        className="cmdk-modal"
        role="dialog"
        aria-modal="true"
        aria-label="Quick Jump Command Palette"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="cmdk-input-row">
          <Search size={16} strokeWidth={1.5} color="var(--muted)" aria-hidden="true" />
          <input
            className="cmdk-input"
            autoFocus
            aria-label="Jump to account, project, document, case, or page"
            placeholder="Jump to account, project, case, or page"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            onKeyDown={handleKeyDown}
          />
          <span className="kbd">Esc</span>
          <button
            type="button"
            className="btn-icon"
            style={{ color: 'var(--muted)' }}
            aria-label="Close quick jump"
            onClick={onClose}
          >
            <X size={16} strokeWidth={1.5} />
          </button>
        </div>

        <div className="cmdk-list">
          {filtered.length === 0 ? (
            <div className="empty-state" style={{ padding: '24px 12px' }}>
              <p>No matching records or pages found.</p>
            </div>
          ) : (
            filtered.map((item, idx) => (
              <button
                key={item.id}
                type="button"
                className={`cmdk-item ${idx === activeIndex ? 'active' : ''}`}
                onMouseEnter={() => setActiveIndex(idx)}
                onClick={() => choose(item)}
              >
                <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0 }}>
                  <span aria-hidden="true">{item.icon}</span>
                  <div style={{ minWidth: 0 }}>
                    <div style={{ fontWeight: 600, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                      {item.label}
                    </div>
                    <div style={{ fontSize: 12, color: 'var(--muted)' }}>{item.subtitle}</div>
                  </div>
                </div>
                <span className="badge badge-gray">{item.category}</span>
              </button>
            ))
          )}
        </div>
      </div>
    </div>
  );
};
