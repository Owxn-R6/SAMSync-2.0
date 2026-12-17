import React from 'react';
import { Link } from 'react-router-dom';
import {
  ArrowRight,
  Briefcase,
  Building2,
  Calendar,
  FileText,
  type LucideIcon,
  Package,
  RotateCcw,
  Ticket,
} from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';

/** Open cases listed on Home before "Open all" takes over. */
export const HOME_CASE_LIMIT = 6;

const SHORTCUTS: { to: string; label: string; icon: LucideIcon }[] = [
  { to: '/accounts', label: 'Accounts', icon: Building2 },
  { to: '/cases', label: 'Cases', icon: Ticket },
  { to: '/documents', label: 'Documents', icon: FileText },
  { to: '/consultancy', label: 'Consultancy', icon: Briefcase },
  { to: '/calendar', label: 'Calendar', icon: Calendar },
  { to: '/releases', label: 'Product Releases', icon: Package },
];

function greeting(hour: number): string {
  if (hour < 12) return 'Good morning';
  if (hour < 18) return 'Good afternoon';
  return 'Good evening';
}

/** A Home card: a title, a link to the full list, and its rows (or a line saying there are none). */
const Panel: React.FC<{ title: string; to: string; linkText: string; empty: string; children: React.ReactNode }> = ({
  title,
  to,
  linkText,
  empty,
  children,
}) => (
  <div className="card">
    <div className="card-header">
      <h2>{title}</h2>
      <Link className="table-link" to={to} style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4 }}>
        <span>{linkText}</span>
        <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
      </Link>
    </div>
    <div className="card-body">
      {React.Children.toArray(children).length === 0 ? (
        <div className="empty-state" style={{ padding: '16px 12px' }}>
          <p style={{ margin: 0 }}>{empty}</p>
        </div>
      ) : (
        <div className="triage-list">{children}</div>
      )}
    </div>
  </div>
);

export const HomePage: React.FC = () => {
  const { isAuthenticatedMode, currentUserName } = useRole();
  const { accounts, renewals, projects, cases, mappings, resetDemoData } = useSamSyncData();
  const { showToast } = useToast();

  const now = new Date();
  const today = now.toISOString().slice(0, 10);
  const firstName = currentUserName.split(' ')[0];

  const hotAccounts = accounts.filter((a) => a.isHotCustomer);
  const flaggedRenewals = renewals.filter((r) => r.expired || r.noticeServed);
  // The next renewals still to come, soonest first
  const upcomingRenewals = renewals
    .filter((r) => !r.expired && r.endDate >= today)
    .sort((a, b) => a.endDate.localeCompare(b.endDate))
    .slice(0, 4);
  const openCases = cases.filter((c) => c.isActive);
  const shownCases = openCases.slice(0, HOME_CASE_LIMIT);
  const pendingMappings = mappings.filter((m) => m.status === 'Pending');
  const activeProjects = projects.filter((p) => p.status !== 'Completed');
  const attention = hotAccounts.length + flaggedRenewals.length + openCases.length;

  const handleReset = () => {
    if (!window.confirm('Reset all local browser edits back to the initial sample dataset?')) return;
    resetDemoData();
    showToast('Workspace reset to initial sample data', 'info');
  };

  const kpis = [
    { to: '/accounts', label: 'HOT escalations', value: hotAccounts.length, sub: `Of ${accounts.length} managed accounts`, alert: 'dot-red' },
    { to: '/reporting', label: 'Renewals to watch', value: flaggedRenewals.length, sub: 'Expired or notice served', alert: 'dot-amber' },
    { to: '/cases', label: 'Open support cases', value: openCases.length, sub: `${pendingMappings.length} ServiceNow mappings pending`, alert: 'dot-amber' },
    { to: '/consultancy', label: 'Active projects', value: activeProjects.length, sub: `${projects.length} projects in total`, alert: null },
  ];

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>
            {greeting(now.getHours())}, {firstName}
          </h1>
          <p className="page-desc">
            {now.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' })} &bull;{' '}
            {attention === 0 ? 'Nothing needs your attention right now.' : `${attention} item${attention === 1 ? '' : 's'} need attention across escalations, renewals and cases.`}
          </p>
        </div>
        {!isAuthenticatedMode && (
          <button type="button" className="btn" onClick={handleReset} title="Reset local browser edits back to initial sample data">
            <RotateCcw size={16} strokeWidth={1.5} aria-hidden="true" />
            <span>Reset demo data</span>
          </button>
        )}
      </div>

      <div className="kpi-grid">
        {kpis.map((k) => (
          <Link key={k.label} to={k.to} className="kpi-card">
            <div className="kpi-label">
              <span>{k.label}</span>
              {k.alert && <span className={`status-dot ${k.value > 0 ? k.alert : 'dot-green'}`} aria-hidden="true" />}
            </div>
            <div className="kpi-value">{k.value}</div>
            <div className="kpi-sub">{k.sub}</div>
          </Link>
        ))}
      </div>

      <div className="triage-grid">
        <Panel title="Open support cases" to="/cases" linkText="All cases" empty="No open support cases">
          {shownCases.map((c) => (
            <Link key={c.id} to={`/cases/${c.id}`} className="triage-item">
              <div>
                <div className="triage-item-title">
                  <span className="mono-id" style={{ marginRight: 8 }}>{c.caseNumber}</span>
                  {c.shortDescription}
                </div>
                <div className="triage-item-meta">
                  {c.accountName} &bull; Assigned: {c.assignedUser}
                </div>
              </div>
              <span className="status-inline">
                <span className={`status-dot ${c.priority === 'P1' ? 'dot-red' : 'dot-amber'}`} aria-hidden="true" />
                <span className="mono-id">{c.priority}</span>
              </span>
            </Link>
          ))}
          {openCases.length > shownCases.length && (
            <Link key="all" to="/cases" className="table-link" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4, padding: '8px 12px' }}>
              <span>Open all {openCases.length} cases</span>
              <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
            </Link>
          )}
          {pendingMappings.length > 0 && (
            <Link key="mappings" to="/mappings" className="triage-item">
              <div>
                <div className="triage-item-title">ServiceNow mappings</div>
                <div className="triage-item-meta">
                  {pendingMappings.length} ServiceNow account{pendingMappings.length === 1 ? '' : 's'} waiting to be mapped
                </div>
              </div>
              <span className="status-inline">
                <span className="status-dot dot-amber" aria-hidden="true" />
                <span>Map</span>
              </span>
            </Link>
          )}
        </Panel>

        <div>
          <Panel title="HOT escalations" to="/accounts" linkText="All accounts" empty="No HOT customer escalations">
            {hotAccounts.map((acc) => (
              <Link key={acc.id} to={`/accounts/${acc.id}`} className="triage-item">
                <div>
                  <div className="triage-item-title">{acc.name}</div>
                  <div className="triage-item-meta">
                    {acc.hotEscalationLevel ?? 'Priority Watch'} &bull; Support: {acc.samSupportOwner}
                  </div>
                </div>
                <span className="status-inline">
                  <span className="status-dot dot-red" aria-hidden="true" />
                  <span>HOT</span>
                </span>
              </Link>
            ))}
          </Panel>

          <Panel title="Upcoming renewals" to="/reporting" linkText="Full report" empty="No renewals coming up">
            {upcomingRenewals.map((ren) => (
              <Link key={ren.id} to={`/accounts/${ren.accountId}`} className="triage-item">
                <div>
                  <div className="triage-item-title">{ren.accountName}</div>
                  <div className="triage-item-meta">
                    Ends <span className="mono-id">{ren.endDate}</span> &bull; {ren.licenseCount.toLocaleString()} licenses
                  </div>
                </div>
                {ren.noticeServed && <span className="badge badge-amber">Notice served</span>}
              </Link>
            ))}
          </Panel>
        </div>
      </div>

      <h2 style={{ fontSize: 15, fontWeight: 650, margin: '8px 0 12px' }}>Go to</h2>
      <div className="kpi-grid">
        {SHORTCUTS.map(({ to, label, icon: Icon }) => (
          <Link key={to} to={to} className="kpi-card" style={{ display: 'flex', alignItems: 'center', gap: 10, padding: '14px 18px' }}>
            <Icon size={18} strokeWidth={1.5} aria-hidden="true" />
            <span style={{ fontWeight: 600 }}>{label}</span>
          </Link>
        ))}
      </div>
    </div>
  );
};
