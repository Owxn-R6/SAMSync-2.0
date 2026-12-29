import { platformSummary } from '../data/accountFieldOptions';
import React, { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import {
  Activity,
  Briefcase,
  Building2,
  Compass,
  FileText,
  Flame,
  Plus,
  Search,
  Ticket,
  X,
} from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useRole, type PermissionAction } from '../auth/RoleContext';
import { usePageContent } from '../context/PageContentContext';
import { offersPage } from './pageAccess';
import { LogActivityDialog } from './LogActivityDialog';

interface CommandPaletteProps {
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
  { id: 'nav-estate-health', label: 'Estate Health', subtitle: 'Hosted Dedicated/SPE servers, Snow SLM & Snow Atlas health', category: 'Navigate', to: '/estate-health', icon: <Activity size={15} /> },
  { id: 'nav-accounts', label: 'Customers', subtitle: 'CRM customer records', category: 'Navigate', to: '/accounts', icon: <Building2 size={15} /> },
  { id: 'nav-hot', label: 'HOT Customers', subtitle: 'Escalations, cases and HOT history', category: 'Navigate', to: '/hot', icon: <Flame size={15} /> },
  { id: 'nav-consultancy', label: 'Consultancy Projects', subtitle: 'Delivery & order pipeline', category: 'Navigate', to: '/consultancy', icon: <Briefcase size={15} /> },
  { id: 'nav-tasks', label: 'Consultancy Tasks', subtitle: 'Project delivery tasks', category: 'Navigate', to: '/consultancy?tab=tasks', icon: <Compass size={15} /> },
  { id: 'nav-docs', label: 'Documents', subtitle: 'Healthchecks & Buildsheets', category: 'Navigate', to: '/documents', icon: <FileText size={15} /> },
  { id: 'nav-reporting', label: 'Reporting', subtitle: 'Joined renewal exposure report', category: 'Navigate', to: '/reporting', icon: <Compass size={15} /> },
  { id: 'nav-cases', label: 'Cases', subtitle: 'Active and closed cases', category: 'Navigate', to: '/cases', icon: <Ticket size={15} /> },
  { id: 'nav-mappings', label: 'ServiceNow Mappings', subtitle: 'Customer ID reconciliation', category: 'Navigate', to: '/mappings', icon: <Compass size={15} /> },
  ...[
    ['/calendar', 'Calendar', 'Team bookings and renewals'],
    ['/problems', 'Problems', 'Known problems behind cases'],
    ['/releases', 'Product Releases', 'Release notes by product'],
    ['/data-quality', 'Data quality', 'Gaps and stale records'],
    ['/mailing-list', 'Mailing list', 'Contacts to export'],
    ['/calendar-admin', 'Calendar Preplanning', 'Administration'],
    ['/help', 'Help', 'Guides and how-tos'],
    ['/reporting?tab=cases', 'Reporting — Case analytics', 'Case volumes and trends'],
    ['/reporting?tab=escalations', 'Reporting — Escalations', 'Escalation tracking'],
    ['/reporting?tab=designer', 'Reporting — Report Designer', 'Build a custom report'],
  ].map(([to, label, subtitle]) => ({ id: `nav-${to}`, label, subtitle, category: 'Navigate', to, icon: <Compass size={15} /> })),
];

// Each opens its page's "new" form; offered on the same permission the page uses
const ACTIONS: [string, string, PermissionAction][] = [
  ['New project', '/consultancy?new=1', 'consultancy:write'],
  ['New document', '/documents?new=1', 'documents:write'],
  ['New customer', '/accounts?new=1', 'accounts:write'],
];

const LOG_ACTIVITY = 'log-activity';

export const CommandPalette: React.FC<CommandPaletteProps> = ({ onClose }) => {
  const { accounts, projects, documents, cases, loadClosedCases, allCasesLoaded } = useSamSyncData();
  const { can } = useRole();
  const { customPages } = usePageContent();
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);
  const searching = query.trim() !== '';
  // Issue #663: "Log activity" asks which customer first, then shows the form
  const [askCustomer, setAskCustomer] = useState(false);
  const [logFor, setLogFor] = useState('');

  // Search covers old closed cases too, which the regular load leaves out.
  useEffect(() => {
    if (searching && !allCasesLoaded) void loadClosedCases().catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once when a search starts
  }, [searching]);

  const actionEntries: PaletteEntry[] = ACTIONS.filter(([, , needs]) => can(needs)).map(([label, to]) => ({
    id: `new-${to}`, label, subtitle: 'Create', category: 'Action', to, icon: <Plus size={15} />,
  }));
  if (can('accounts:write')) actionEntries.push({ id: LOG_ACTIVITY, label: 'Log activity', subtitle: 'Pick a customer', category: 'Action', to: '', icon: <Plus size={15} /> });
  const pageEntries: PaletteEntry[] = [
    ...actionEntries,
    // Mappings is view-only without the edit right: out of the menu for those roles, but still found here
    ...ROUTE_ENTRIES.filter((e) => e.to === '/mappings' || offersPage(can, e.to)),
    ...customPages.map((cp) => ({ id: `custom-${cp.slug}`, label: cp.title, subtitle: 'Custom page', category: 'Navigate', to: `/custom/${cp.slug}`, icon: <Compass size={15} /> })),
  ];

  const recordEntries = useMemo<PaletteEntry[]>(() => {
    const accItems: PaletteEntry[] = accounts.map((a) => ({
      id: `acc-${a.id}`,
      label: a.name,
      subtitle: `${platformSummary(a)} • ${a.platformLocation}`,
      category: a.isHotCustomer ? 'HOT Customer' : 'Customer',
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

    return [...accItems, ...prjItems, ...docItems, ...caseItems];
  }, [accounts, projects, documents, cases]);

  const q = query.trim().toLowerCase();
  const matches = (item: PaletteEntry) =>
    item.label.toLowerCase().includes(q) ||
    item.subtitle.toLowerCase().includes(q) ||
    item.category.toLowerCase().includes(q);
  // A page searched for by name comes before records, or enough matching records would push it off the list
  const named = (e: PaletteEntry) => e.label.toLowerCase().includes(q);
  const filtered = askCustomer
    ? accounts
        .filter((a) => a.name.toLowerCase().includes(q))
        .slice(0, 12)
        .map((a) => ({ id: a.id, label: a.name, subtitle: 'Log activity', category: 'Customer', to: '', icon: <Building2 size={15} /> }))
    : !q
    ? [...actionEntries, ...recordEntries, ...pageEntries.slice(actionEntries.length)].slice(0, 10)
    : [...pageEntries.filter(named), ...recordEntries.filter(matches), ...pageEntries.filter((e) => !named(e) && matches(e))].slice(0, 12);

  const choose = (entry: PaletteEntry) => {
    if (askCustomer) return setLogFor(entry.id);
    if (entry.id === LOG_ACTIVITY) {
      setAskCustomer(true);
      setQuery('');
      return setActiveIndex(0);
    }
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

  if (logFor) return <LogActivityDialog accountId={logFor} onClose={onClose} />;

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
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
            aria-label={askCustomer ? 'Which customer is the activity with?' : 'Jump to customer, project, document, case, or page'}
            placeholder={askCustomer ? 'Which customer?' : 'Jump to customer, project, case, or page'}
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setActiveIndex(0);
            }}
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
