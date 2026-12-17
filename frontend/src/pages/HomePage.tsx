import React from 'react';
import { Link } from 'react-router-dom';
import { ArrowRight, RotateCcw } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { LatestReleasesCard } from '../components/LatestReleasesCard';

/** Open cases listed on Home before "Open all" takes over. */
export const HOME_CASE_LIMIT = 6;

export const HomePage: React.FC = () => {
  const { isAuthenticatedMode } = useRole();
  const { accounts, renewals, projects, cases, mappings, resetDemoData } =
    useSamSyncData();
  const { showToast } = useToast();

  const hotAccounts = accounts.filter((a) => a.isHotCustomer);
  const sortedRenewals = [...renewals].sort((a, b) => a.endDate.localeCompare(b.endDate));
  const flaggedRenewals = sortedRenewals.filter((r) => r.expired || r.noticeServed);

  const openCases = cases.filter((c) => c.isActive);
  // Home shows the first few; the rest are a click away on the cases page
  const shownCases = openCases.slice(0, HOME_CASE_LIMIT);
  const pendingMappings = mappings.filter((m) => m.status === 'Pending');
  const activeProjects = projects.filter((p) => p.status !== 'Completed');

  const handleReset = () => {
    if (!window.confirm('Reset all local browser edits back to the initial sample dataset?')) return;
    resetDemoData();
    showToast('Workspace reset to initial sample data', 'info');
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Operations overview</h1>
          <p className="page-desc">
            Active escalations, upcoming renewals and open cases across {accounts.length} managed accounts and {activeProjects.length} active projects
          </p>
        </div>
        {!isAuthenticatedMode && (
          <button
            type="button"
            className="btn"
            onClick={handleReset}
            title="Reset local browser edits back to initial sample data"
          >
            <RotateCcw size={16} strokeWidth={1.5} aria-hidden="true" />
            <span>Reset demo data</span>
          </button>
        )}
      </div>

      <div className="kpi-grid">
        <Link to="/accounts" className="kpi-card">
          <div className="kpi-label">
            <span>HOT escalations</span>
            <span className={`status-dot ${hotAccounts.length > 0 ? 'dot-red' : 'dot-green'}`} aria-hidden="true" />
          </div>
          <div className="kpi-value">{hotAccounts.length}</div>
          <div className="kpi-sub">Out of {accounts.length} managed accounts</div>
        </Link>
        <Link to="/reporting" className="kpi-card">
          <div className="kpi-label">
            <span>Renewal watchlist</span>
            <span className={`status-dot ${flaggedRenewals.length > 0 ? 'dot-amber' : 'dot-green'}`} aria-hidden="true" />
          </div>
          <div className="kpi-value">{flaggedRenewals.length}</div>
          <div className="kpi-sub">Expired or notice served ({renewals.length} total)</div>
        </Link>
        <Link to="/cases" className="kpi-card">
          <div className="kpi-label">
            <span>Open support cases</span>
            <span className={`status-dot ${openCases.length > 0 ? 'dot-amber' : 'dot-green'}`} aria-hidden="true" />
          </div>
          <div className="kpi-value">{openCases.length}</div>
          <div className="kpi-sub">{pendingMappings.length} ServiceNow mappings pending</div>
        </Link>
      </div>

      <div className="triage-grid">
        <div>
          <div className="card">
            <div className="card-header">
              <h2>HOT customer escalations</h2>
              <Link className="table-link" to="/accounts" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                <span>All accounts</span>
                <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              {hotAccounts.length === 0 ? (
                <div className="empty-state" style={{ padding: '16px 12px' }}>
                  <p style={{ margin: 0 }}>No active HOT customer escalations</p>
                </div>
              ) : (
                <div className="triage-list">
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
                </div>
              )}
            </div>
          </div>

          <div className="card" style={{ marginBottom: 0 }}>
            <div className="card-header">
              <h2>Renewal watchlist</h2>
              <Link className="table-link" to="/reporting" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                <span>Full report</span>
                <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              {sortedRenewals.length === 0 ? (
                <div className="empty-state" style={{ padding: '16px 12px' }}>
                  <p style={{ margin: 0 }}>No renewals recorded</p>
                </div>
              ) : (
                <div className="triage-list">
                  {sortedRenewals.slice(0, 4).map((ren) => (
                    <Link key={ren.id} to={`/accounts/${ren.accountId}`} className="triage-item">
                      <div>
                        <div className="triage-item-title">{ren.accountName}</div>
                        <div className="triage-item-meta">
                          Ends <span className="mono-id">{ren.endDate}</span> &bull; {ren.licenseCount.toLocaleString()} licenses &bull; {ren.dealLength}
                        </div>
                      </div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                        {ren.noticeServed && (
                          <span className="badge badge-amber">Notice served</span>
                        )}
                        <span className="status-inline">
                          <span className={`status-dot ${ren.expired ? 'dot-red' : 'dot-green'}`} aria-hidden="true" />
                          <span>{ren.expired ? 'Expired' : 'Active'}</span>
                        </span>
                      </div>
                    </Link>
                  ))}
                </div>
              )}
            </div>
          </div>
        </div>

        <div>
          <div className="card" style={{ marginBottom: 0 }}>
            <div className="card-header">
              <h2>Open support cases and mappings</h2>
              <Link className="table-link" to="/cases" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                <span>All cases</span>
                <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              {openCases.length === 0 && pendingMappings.length === 0 ? (
                <div className="empty-state" style={{ padding: '16px 12px' }}>
                  <p style={{ margin: 0 }}>No open support cases or pending mappings</p>
                </div>
              ) : (
                <div className="triage-list">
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
                    <Link to="/cases" className="table-link" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4, padding: '8px 12px' }}>
                      <span>Open all {openCases.length} cases</span>
                      <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
                    </Link>
                  )}
                  {pendingMappings.map((m) => (
                    <Link key={m.id} to="/mappings" className="triage-item">
                      <div>
                        <div className="triage-item-title">{m.serviceNowAccountName}</div>
                        <div className="triage-item-meta">
                          Unmapped ServiceNow ID: <span className="mono-id">{m.serviceNowId}</span>
                        </div>
                      </div>
                      <span className="status-inline">
                        <span className="status-dot dot-amber" aria-hidden="true" />
                        <span>Map</span>
                      </span>
                    </Link>
                  ))}
                </div>
              )}
            </div>
          </div>
        </div>
      </div>

      <div style={{ marginTop: 16 }}>
        <LatestReleasesCard />
      </div>
    </div>
  );
};
