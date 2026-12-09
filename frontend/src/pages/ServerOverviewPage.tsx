import React, { useState } from 'react';
import { ChevronDown, ChevronRight, Search, Server } from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { HealthStatus } from '../types';

export const ServerOverviewPage: React.FC = () => {
  const { servers } = useSamSyncData();
  const [search, setSearch] = useState('');
  const [expandedIds, setExpandedIds] = useState<string[]>(() =>
    servers[0]?.id ? [servers[0].id] : []
  );

  const statusLabel = (status: HealthStatus) =>
    status === 'Green' ? 'Compliant' : status === 'Amber' ? 'Needs Review' : 'Critical';

  const automationBadgeClass = (status: 'Success' | 'Warning' | 'Failed') =>
    status === 'Success' ? 'badge-green' : status === 'Warning' ? 'badge-amber' : 'badge-red';

  const filtered = servers.filter(
    (s) =>
      s.serverName.toLowerCase().includes(search.toLowerCase()) ||
      s.accountName.toLowerCase().includes(search.toLowerCase()) ||
      s.purpose.toLowerCase().includes(search.toLowerCase())
  );

  const toggleExpand = (id: string) => {
    setExpandedIds((prev) =>
      prev.includes(id) ? prev.filter((item) => item !== id) : [...prev, id]
    );
  };

  const allExpanded = filtered.length > 0 && filtered.every((s) => expandedIds.includes(s.id));

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Server Overview</h1>
          <p className="page-desc">
            Hosted Snow &amp; SAM server health across CPU, drive capacity, Windows services, and scheduled jobs.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button
            type="button"
            className="btn"
            onClick={() =>
              setExpandedIds(allExpanded ? [] : filtered.map((s) => s.id))
            }
          >
            {allExpanded ? 'Collapse All' : 'Expand All'}
          </button>
        </div>
      </div>

      <div className="toolbar">
        <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search servers by hostname, customer, or role"
                  placeholder="Search servers"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
          {search.trim() !== '' && (
            <button type="button" className="btn" onClick={() => setSearch('')}>
              Clear search
            </button>
          )}
        </div>
        <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
          Showing {filtered.length} of {servers.length} servers
        </span>
      </div>

      {filtered.length === 0 ? (
        <div className="card">
          <div className="card-body empty-state">
            <Server size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
            <p>No servers match &ldquo;{search}&rdquo;.</p>
            <button type="button" className="btn" onClick={() => setSearch('')}>
              Clear search
            </button>
          </div>
        </div>
      ) : (
        filtered.map((srv) => {
          const isOpen = expandedIds.includes(srv.id);
          const cpuCrit = srv.cpuUsagePercent > 90;
          const lowDisk = srv.drives.some((d) => (d.freeGb / d.totalGb) * 100 < 10);
          const stoppedService = srv.services.some((s) => s.status !== 'Running');
          const failedAuto = srv.automations.some((a) => a.lastRunStatus === 'Failed');
          const hasAlert = cpuCrit || lowDisk || stoppedService || failedAuto;

          return (
            <div key={srv.id} className="accordion-card">
              <button
                type="button"
                className="accordion-header"
                aria-expanded={isOpen}
                onClick={() => toggleExpand(srv.id)}
              >
                <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                  {isOpen ? (
                    <ChevronDown size={16} strokeWidth={1.5} aria-hidden="true" />
                  ) : (
                    <ChevronRight size={16} strokeWidth={1.5} aria-hidden="true" />
                  )}
                  <Server size={16} strokeWidth={1.5} color="var(--text-secondary)" aria-hidden="true" />
                  <div>
                    <div className="mono-id" style={{ color: 'var(--text)', fontWeight: 500, fontSize: 13 }}>
                      {srv.serverName}
                    </div>
                    <div style={{ fontSize: 12, color: 'var(--muted)' }}>
                      {srv.accountName} &bull; {srv.purpose} &bull; v{srv.applicationVersion}
                    </div>
                  </div>
                </div>

                <div style={{ display: 'flex', alignItems: 'center', gap: 16, flexWrap: 'wrap' }}>
                  <span className="status-inline">
                    <span className={`status-dot ${cpuCrit ? 'dot-red' : 'dot-green'}`} aria-hidden="true" />
                    <span className="mono-id">CPU {srv.cpuUsagePercent}%</span>
                  </span>
                  <span className="status-inline">
                    <span className={`status-dot ${srv.hardwareSpecStatus === 'Green' ? 'dot-green' : srv.hardwareSpecStatus === 'Amber' ? 'dot-amber' : 'dot-red'}`} aria-hidden="true" />
                    <span>Spec: {statusLabel(srv.hardwareSpecStatus)}</span>
                  </span>
                  <span className={`badge ${hasAlert ? 'badge-red' : 'badge-green'}`}>
                    {hasAlert ? 'Attention required' : 'Healthy'}
                  </span>
                </div>
              </button>

              {isOpen && (
                <div className="accordion-body">
                  <div className="detail-grid" style={{ marginBottom: 14 }}>
                    <div className="detail-field">
                      <div className="lbl">OS &amp; Hardware</div>
                      <div className="val">
                        {srv.operatingSystem} &bull; {srv.cpuSpec} / {srv.ramGb} GB RAM
                      </div>
                    </div>
                    <div className="detail-field">
                      <div className="lbl">RAM Usage &amp; Backups</div>
                      <div className="val">
                        {srv.ramUsageGb} / {srv.ramGb} GB &bull; Backup: {srv.backupMethod}
                      </div>
                    </div>
                  </div>

                  <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(260px, 1fr))', gap: 14 }}>
                    <div className="card" style={{ marginBottom: 0 }}>
                      <div className="card-header">
                        <h3>Storage Drives</h3>
                      </div>
                      <div className="card-body">
                        {srv.drives.map((d) => {
                          const pctFree = Math.round((d.freeGb / d.totalGb) * 100);
                          return (
                            <div
                              key={d.driveName}
                              style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 6 }}
                            >
                              <strong>{d.driveName}</strong>
                              <span className={`badge ${pctFree < 10 ? 'badge-red' : 'badge-green'}`}>
                                {d.freeGb} GB free / {d.totalGb} GB ({pctFree}%)
                              </span>
                            </div>
                          );
                        })}
                      </div>
                    </div>

                    <div className="card" style={{ marginBottom: 0 }}>
                      <div className="card-header">
                        <h3>Windows Services</h3>
                      </div>
                      <div className="card-body">
                        {srv.services.map((s) => (
                          <div
                            key={s.serviceName}
                            style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 6 }}
                          >
                            <span>{s.serviceName}</span>
                            <span className={`badge ${s.status === 'Running' ? 'badge-green' : 'badge-red'}`}>
                              {s.status}
                            </span>
                          </div>
                        ))}
                      </div>
                    </div>

                    <div className="card" style={{ marginBottom: 0 }}>
                      <div className="card-header">
                        <h3>Scheduled Jobs</h3>
                      </div>
                      <div className="card-body">
                        {srv.automations.map((a) => (
                          <div
                            key={a.automationName}
                            style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 6 }}
                          >
                            <span>{a.automationName}</span>
                            <span className={`badge ${automationBadgeClass(a.lastRunStatus)}`}>
                              {a.lastRunStatus}
                            </span>
                          </div>
                        ))}
                      </div>
                    </div>
                  </div>
                </div>
              )}
            </div>
          );
        })
      )}
    </div>
  );
};
