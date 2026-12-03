import React from 'react';
import { Link } from 'react-router-dom';
import {
  Activity,
  ArrowRight,
  CalendarClock,
  Flame,
  Link2,
  RotateCcw,
  Ticket,
} from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';

export const HomePage: React.FC = () => {
  const { accounts, renewals, projects, servers, cases, mappings, resetDemoData } =
    useSamSyncData();
  const { showToast } = useToast();

  const hotAccounts = accounts.filter((a) => a.isHotCustomer);
  const sortedRenewals = [...renewals].sort((a, b) => a.endDate.localeCompare(b.endDate));
  const flaggedRenewals = sortedRenewals.filter((r) => r.expired || r.noticeServed);

  const serverAlerts = servers.filter((srv) => {
    const cpuCrit = srv.cpuUsagePercent > 90;
    const lowDisk = srv.drives.some((d) => (d.freeGb / d.totalGb) * 100 < 10);
    const stoppedService = srv.services.some((s) => s.status !== 'Running');
    const failedAuto = srv.automations.some((a) => a.lastRunStatus === 'Failed');
    return cpuCrit || lowDisk || stoppedService || failedAuto;
  });

  const openCases = cases.filter((c) => c.isActive);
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
          <h1>Daily SAM Triage Cockpit</h1>
          <p className="page-desc">
            Active escalations, upcoming renewals, hosted server exceptions, and open support cases across {accounts.length} managed accounts and {activeProjects.length} active projects.
          </p>
        </div>
        <button
          type="button"
          className="btn"
          onClick={handleReset}
          title="Reset local browser edits back to initial sample data"
        >
          <RotateCcw size={14} aria-hidden="true" /> Reset Demo Data
        </button>
      </div>

      <div className="kpi-grid">
        <Link to="/accounts" className="kpi-card">
          <div className="kpi-label">HOT Escalations</div>
          <div className="kpi-value">{hotAccounts.length}</div>
          <div className="kpi-sub">Out of {accounts.length} managed accounts</div>
        </Link>
        <Link to="/reporting" className="kpi-card">
          <div className="kpi-label">Renewal Watchlist</div>
          <div className="kpi-value">{flaggedRenewals.length}</div>
          <div className="kpi-sub">Expired or notice served ({renewals.length} total)</div>
        </Link>
        <Link to="/servers" className="kpi-card">
          <div className="kpi-label">Server Alerts</div>
          <div className="kpi-value">{serverAlerts.length}</div>
          <div className="kpi-sub">Of {servers.length} hosted Snow servers</div>
        </Link>
        <Link to="/cases" className="kpi-card">
          <div className="kpi-label">Open Support Cases</div>
          <div className="kpi-value">{openCases.length}</div>
          <div className="kpi-sub">{pendingMappings.length} ServiceNow mapping(s) pending</div>
        </Link>
      </div>

      <div className="triage-grid">
        <div>
          <div className="card">
            <div className="card-header">
              <h2>
                <Flame size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                HOT Customer Escalations
              </h2>
              <Link className="table-link" to="/accounts" style={{ fontSize: 12.5 }}>
                All Accounts <ArrowRight size={12} style={{ verticalAlign: 'middle' }} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              {hotAccounts.length === 0 ? (
                <div className="empty-state" style={{ padding: '18px 12px' }}>
                  <p style={{ margin: 0 }}>No active HOT customer escalations.</p>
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
                      <span className="badge badge-red">HOT</span>
                    </Link>
                  ))}
                </div>
              )}
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h2>
                <CalendarClock size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                Renewal Watchlist
              </h2>
              <Link className="table-link" to="/reporting" style={{ fontSize: 12.5 }}>
                Full Report <ArrowRight size={12} style={{ verticalAlign: 'middle' }} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              {sortedRenewals.length === 0 ? (
                <div className="empty-state" style={{ padding: '18px 12px' }}>
                  <p style={{ margin: 0 }}>No renewals recorded.</p>
                </div>
              ) : (
                <div className="triage-list">
                  {sortedRenewals.slice(0, 4).map((ren) => (
                    <Link key={ren.id} to={`/accounts/${ren.accountId}`} className="triage-item">
                      <div>
                        <div className="triage-item-title">{ren.accountName}</div>
                        <div className="triage-item-meta">
                          Ends {ren.endDate} &bull; {ren.licenseCount.toLocaleString()} licenses &bull; {ren.dealLength}
                        </div>
                      </div>
                      <div style={{ display: 'flex', gap: 6 }}>
                        {ren.noticeServed && <span className="badge badge-amber">Notice</span>}
                        <span className={`badge ${ren.expired ? 'badge-red' : 'badge-green'}`}>
                          {ren.expired ? 'Expired' : 'Active'}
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
          <div className="card">
            <div className="card-header">
              <h2>
                <Activity size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                Server Health Exceptions
              </h2>
              <Link className="table-link" to="/servers" style={{ fontSize: 12.5 }}>
                Server Overview <ArrowRight size={12} style={{ verticalAlign: 'middle' }} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              {serverAlerts.length === 0 ? (
                <div className="empty-state" style={{ padding: '18px 12px' }}>
                  <p style={{ margin: 0 }}>All hosted servers are reporting healthy telemetry.</p>
                </div>
              ) : (
                <div className="triage-list">
                  {serverAlerts.map((srv) => (
                    <Link key={srv.id} to="/servers" className="triage-item">
                      <div>
                        <div className="triage-item-title">{srv.serverName}</div>
                        <div className="triage-item-meta">
                          {srv.accountName} &bull; CPU {srv.cpuUsagePercent}% &bull; {srv.purpose}
                        </div>
                      </div>
                      <span className="badge badge-red">Attention</span>
                    </Link>
                  ))}
                </div>
              )}
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h2>
                <Ticket size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                Open Support Cases &amp; Pending Mappings
              </h2>
              <Link className="table-link" to="/cases" style={{ fontSize: 12.5 }}>
                All Cases <ArrowRight size={12} style={{ verticalAlign: 'middle' }} aria-hidden="true" />
              </Link>
            </div>
            <div className="card-body">
              <div className="triage-list">
                {openCases.map((c) => (
                  <Link key={c.id} to={`/cases/${c.id}`} className="triage-item">
                    <div>
                      <div className="triage-item-title">
                        {c.caseNumber} &mdash; {c.shortDescription}
                      </div>
                      <div className="triage-item-meta">
                        {c.accountName} &bull; Assigned: {c.assignedUser}
                      </div>
                    </div>
                    <span className={`badge ${c.priority === 'P1' ? 'badge-red' : 'badge-amber'}`}>
                      {c.priority}
                    </span>
                  </Link>
                ))}
                {pendingMappings.map((m) => (
                  <Link key={m.id} to="/mappings" className="triage-item">
                    <div>
                      <div className="triage-item-title">
                        <Link2 size={13} style={{ verticalAlign: 'middle', marginRight: 5 }} aria-hidden="true" />
                        {m.serviceNowAccountName}
                      </div>
                      <div className="triage-item-meta">
                        Unmapped ServiceNow ID: {m.serviceNowId}
                      </div>
                    </div>
                    <span className="badge badge-amber">Map Account</span>
                  </Link>
                ))}
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
};
