import React, { useEffect, useState } from 'react';
import { ChevronDown, ChevronRight, Server } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockServers } from '../data/mockData';
import { HealthStatus, MasterServer } from '../types';

export const ServerOverviewPage: React.FC = () => {
  const { role } = useRole();
  const [servers, setServers] = useState<MasterServer[]>(mockServers);
  const [expandedId, setExpandedId] = useState<string | null>(mockServers[0]?.id ?? null);

  useEffect(() => {
    fetchWithFallback<MasterServer[]>('/servers', role, mockServers).then((r) =>
      setServers(r.data)
    );
  }, [role]);

  const statusBadgeClass = (status: HealthStatus) =>
    status === 'Green' ? 'badge-green' : status === 'Amber' ? 'badge-amber' : 'badge-red';

  const automationBadgeClass = (status: 'Success' | 'Warning' | 'Failed') =>
    status === 'Success' ? 'badge-green' : status === 'Warning' ? 'badge-amber' : 'badge-red';

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Server Overview</h2>
          <p className="page-desc">
            Mirrors Canvas App <code>oh_serveroverview_b2bbe</code> with corrected RAG evaluation (<code>&quot;Success&quot;</code> now renders Green instead of Critical Red).
          </p>
        </div>
      </div>

      {servers.map((srv) => {
        const isOpen = expandedId === srv.id;
        const cpuCrit = srv.cpuUsagePercent > 90;
        const lowDisk = srv.drives.some((d) => (d.freeGb / d.totalGb) * 100 < 10);
        const stoppedService = srv.services.some((s) => s.status !== 'Running');
        const failedAuto = srv.automations.some((a) => a.lastRunStatus === 'Failed');
        const hasAlert = cpuCrit || lowDisk || stoppedService || failedAuto;

        return (
          <div key={srv.id} className="accordion-card">
            <div
              className="accordion-header"
              onClick={() => setExpandedId(isOpen ? null : srv.id)}
            >
              <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                {isOpen ? <ChevronDown size={18} /> : <ChevronRight size={18} />}
                <Server size={18} color="#1a3a63" />
                <div>
                  <div style={{ fontWeight: 700, color: 'var(--navy)' }}>{srv.serverName}</div>
                  <div style={{ fontSize: 12, color: 'var(--muted)' }}>
                    {srv.accountName} &bull; {srv.purpose} &bull; v{srv.applicationVersion}
                  </div>
                </div>
              </div>

              <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                <span className={`badge ${cpuCrit ? 'badge-red' : 'badge-green'}`}>
                  CPU: {srv.cpuUsagePercent}%
                </span>
                <span className={`badge ${statusBadgeClass(srv.hardwareSpecStatus)}`}>
                  Hardware Spec: {srv.hardwareSpecStatus}
                </span>
                <span className={`badge ${statusBadgeClass(srv.applicationVersionStatus)}`}>
                  App Version: {srv.applicationVersionStatus}
                </span>
                <span className={`badge ${hasAlert ? 'badge-red' : 'badge-green'}`}>
                  {hasAlert ? 'Attention Required' : 'Healthy'}
                </span>
              </div>
            </div>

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
                          <span
                            className={`badge ${
                              s.status === 'Running' ? 'badge-green' : 'badge-red'
                            }`}
                          >
                            {s.status}
                          </span>
                        </div>
                      ))}
                    </div>
                  </div>

                  <div className="card" style={{ marginBottom: 0 }}>
                    <div className="card-header">
                      <h3>Automation Status</h3>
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
      })}
    </div>
  );
};
