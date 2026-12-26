import React from 'react';
import { Link } from 'react-router-dom';
import { AlertTriangle, Download, Flame, X } from 'lucide-react';
import { useRole } from '../../auth/RoleContext';
import { ApplicationVersionSelect } from '../../components/ApplicationVersionSelect';
import { Combobox } from '../../components/Combobox';
import type { Account, HealthStatus, MasterServer } from '../../types';
import {
  SPE_ENVIRONMENTS,
  describeServerIssues,
  downloadAgentConfig,
  formatCheckInAge,
  ragBadgeClass,
} from '../../utils/serverHealth';
import { SERVER_PURPOSES } from './shared';

interface Props {
  canEdit: boolean;
  editingServer: MasterServer;
  setEditingServer: (server: MasterServer | null) => void;
  savingServer: boolean;
  handleSaveServer: (e: React.FormEvent) => Promise<void>;
  accounts?: Account[];
}

/** Adds or edits a Dedicated or shared SPE server. Servers save straight away, not with the document. */
export const ServerDrawer: React.FC<Props> = ({
  canEdit,
  editingServer,
  setEditingServer,
  savingServer,
  handleSaveServer,
  accounts,
}) => {
  const { role } = useRole();
  const isSpe = editingServer.hostingType === 'SPE';
  const issues = editingServer.id ? describeServerIssues(editingServer) : [];
  const checkIn = formatCheckInAge(editingServer.lastTelemetryAt);

  return (
    <div className="overlay" data-dismiss onClick={() => setEditingServer(null)}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <h3>{editingServer.id ? editingServer.serverName : 'Add Server'}</h3>
            {isSpe ? (
              <span className="badge badge-blue">
                {editingServer.speEnvironment ? `SPE ${editingServer.speEnvironment}` : 'SPE Shared'}
              </span>
            ) : (
              <span className="badge badge-gray">Dedicated</span>
            )}
          </div>
          <button className="btn-icon" aria-label="Close" onClick={() => setEditingServer(null)}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={handleSaveServer} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            {editingServer.id && (
              <div
                className="card"
                style={{
                  marginBottom: 16,
                  borderColor: issues.length > 0 ? 'var(--red-fg, #dc2626)' : undefined,
                }}
              >
                <div className="card-header" style={{ padding: '10px 12px' }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    {issues.length > 0 && <AlertTriangle size={15} color="var(--red-fg, #dc2626)" aria-hidden="true" />}
                    <strong>Active Alerts &amp; Live Telemetry</strong>
                  </div>
                  <span className={`badge ${ragBadgeClass(editingServer.monitorRag)}`}>
                    {editingServer.monitorRag ? `${editingServer.monitorRag} · ${checkIn.text}` : 'Not monitored'}
                  </span>
                </div>
                <div className="card-body" style={{ padding: '10px 12px', display: 'grid', gap: 8 }}>
                  {issues.length > 0 ? (
                    <ul style={{ margin: 0, paddingLeft: 18, fontSize: 13 }}>
                      {issues.map((issue) => (
                        <li key={issue}>{issue}</li>
                      ))}
                    </ul>
                  ) : (
                    <div style={{ fontSize: 13, color: 'var(--text-secondary)' }}>
                      No active server alerts reported.
                    </div>
                  )}

                  {editingServer.services.length > 0 && (
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                      {editingServer.services.map((svc) => (
                        <span
                          key={svc.serviceName}
                          className={`badge ${svc.status.toLowerCase() === 'running' ? 'badge-green' : 'badge-red'}`}
                        >
                          {svc.serviceName}: {svc.status}
                        </span>
                      ))}
                    </div>
                  )}

                  {editingServer.folders && editingServer.folders.length > 0 && (
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                      {editingServer.folders.map((f) => (
                        <span key={f.path} className={`badge ${ragBadgeClass(f.status)}`}>
                          {f.isErrorFolder ? 'Error' : 'Queue'}: {f.fileCount} files
                        </span>
                      ))}
                    </div>
                  )}

                  {editingServer.database && (
                    <div style={{ fontSize: 12.5 }}>
                      <span className={`badge ${ragBadgeClass(editingServer.database.status)}`}>
                        DB: {editingServer.database.reachable ? 'Reachable' : 'Unreachable'}
                        {editingServer.database.latencyMs != null ? ` (${editingServer.database.latencyMs} ms)` : ''}
                      </span>
                      {editingServer.database.error && (
                        <span style={{ marginLeft: 8, color: 'var(--text-secondary)' }}>{editingServer.database.error}</span>
                      )}
                    </div>
                  )}

                  {editingServer.impactedAccounts && editingServer.impactedAccounts.length > 0 && (
                    <div>
                      <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginBottom: 4 }}>
                        Impacted customers ({editingServer.impactedAccounts.length}):
                      </div>
                      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                        {editingServer.impactedAccounts.map((acc) => (
                          <Link
                            key={acc.id}
                            to={`/accounts/${encodeURIComponent(acc.id)}`}
                            className={`badge ${acc.isHotCustomer ? 'badge-red' : 'badge-blue'}`}
                            onClick={() => setEditingServer(null)}
                          >
                            {acc.isHotCustomer && <Flame size={11} aria-hidden="true" />} {acc.name}
                          </Link>
                        ))}
                      </div>
                    </div>
                  )}
                </div>
              </div>
            )}

            <div className="form-grid">
              <div className="form-group full">
                <label htmlFor="doc-server-name">Server Name</label>
                <input
                  id="doc-server-name"
                  className="input"
                  disabled={!canEdit}
                  required
                  maxLength={200}
                  placeholder="e.g. SC-SLM-CP01.dev.internal"
                  value={editingServer.serverName}
                  onChange={(e) => setEditingServer({ ...editingServer, serverName: e.target.value })}
                />
              </div>

              <div className="form-group">
                <label htmlFor="doc-hosting-type">Hosting Type</label>
                <Combobox
                  id="doc-hosting-type"
                  className="select"
                  disabled={!canEdit}
                  value={editingServer.hostingType ?? 'Dedicated'}
                  onChange={(e) => {
                    const nextType = e.target.value as 'Dedicated' | 'SPE';
                    setEditingServer({
                      ...editingServer,
                      hostingType: nextType,
                      speEnvironment: nextType === 'SPE' ? editingServer.speEnvironment ?? '2' : null,
                    });
                  }}
                >
                  <option value="Dedicated">Dedicated (Single Customer)</option>
                  <option value="SPE">SPE (Shared Environment)</option>
                </Combobox>
              </div>

              {isSpe ? (
                <div className="form-group">
                  <label htmlFor="doc-spe-env">SPE Environment</label>
                  <Combobox
                    id="doc-spe-env"
                    className="select"
                    disabled={!canEdit}
                    value={editingServer.speEnvironment ?? '2'}
                    onChange={(e) =>
                      setEditingServer({ ...editingServer, speEnvironment: e.target.value })
                    }
                  >
                    {SPE_ENVIRONMENTS.map((env) => (
                      <option key={env} value={env}>
                        SPE {env}
                      </option>
                    ))}
                  </Combobox>
                </div>
              ) : accounts ? (
                <div className="form-group">
                  <label htmlFor="doc-account-link">Customer Account</label>
                  <Combobox
                    id="doc-account-link"
                    className="select"
                    disabled={!canEdit || Boolean(editingServer.id)}
                    value={editingServer.accountId}
                    onChange={(e) => {
                      const selected = accounts.find((a) => a.id === e.target.value);
                      setEditingServer({
                        ...editingServer,
                        accountId: e.target.value,
                        accountName: selected?.name ?? '',
                      });
                    }}
                  >
                    <option value="">Unassigned</option>
                    {accounts.map((acc) => (
                      <option key={acc.id} value={acc.id}>
                        {acc.name}
                      </option>
                    ))}
                  </Combobox>
                </div>
              ) : (
                <div className="form-group">
                  <label htmlFor="doc-owner-readonly-acc">Customer Account</label>
                  <input
                    id="doc-owner-readonly-acc"
                    className="input"
                    disabled
                    value={editingServer.accountName || 'Unassigned'}
                  />
                </div>
              )}

              <div className="form-group">
                <label htmlFor="doc-owner">Owner</label>
                <Combobox
                  id="doc-owner"
                  className="select"
                  disabled={!canEdit}
                  value={editingServer.owner}
                  onChange={(e) =>
                    setEditingServer({ ...editingServer, owner: e.target.value as MasterServer['owner'] })
                  }
                >
                  <option value="Softcat Owned">Softcat Owned</option>
                  <option value="Customer Owned">Customer Owned</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="doc-purpose">Purpose</label>
                <Combobox
                  id="doc-purpose"
                  className="select"
                  disabled={!canEdit}
                  value={editingServer.purpose}
                  onChange={(e) =>
                    setEditingServer({ ...editingServer, purpose: e.target.value as MasterServer['purpose'] })
                  }
                >
                  {SERVER_PURPOSES.map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="doc-operating-system">Operating System</label>
                <input
                  id="doc-operating-system"
                  className="input"
                  disabled={!canEdit}
                  value={editingServer.operatingSystem}
                  onChange={(e) => setEditingServer({ ...editingServer, operatingSystem: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-cpu">CPU</label>
                <input
                  id="doc-cpu"
                  className="input"
                  disabled={!canEdit}
                  placeholder="e.g. 8 vCPU"
                  value={editingServer.cpuSpec}
                  onChange={(e) => setEditingServer({ ...editingServer, cpuSpec: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-ram-gb">RAM (GB)</label>
                <input
                  id="doc-ram-gb"
                  className="input"
                  type="number"
                  min={0}
                  max={65536}
                  disabled={!canEdit}
                  value={editingServer.ramGb}
                  onChange={(e) =>
                    setEditingServer({ ...editingServer, ramGb: Math.max(0, Number(e.target.value) || 0) })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-disk-storage">Disk Storage</label>
                <input
                  id="doc-disk-storage"
                  className="input"
                  disabled={!canEdit}
                  placeholder="e.g. C: 120 GB, D: 500 GB"
                  value={editingServer.diskStorageSummary}
                  onChange={(e) => setEditingServer({ ...editingServer, diskStorageSummary: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-backup-method">Backup Method</label>
                <Combobox
                  id="doc-backup-method"
                  className="select"
                  disabled={!canEdit}
                  value={editingServer.backupMethod}
                  onChange={(e) =>
                    setEditingServer({
                      ...editingServer,
                      backupMethod: e.target.value as MasterServer['backupMethod'],
                    })
                  }
                >
                  <option value="Druva">Druva</option>
                  <option value="Local">Local</option>
                  <option value="No Backups">No Backups</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="doc-backup-frequency">Backup Frequency</label>
                <input
                  id="doc-backup-frequency"
                  className="input"
                  disabled={!canEdit}
                  placeholder="e.g. Daily"
                  value={editingServer.backupFrequency}
                  onChange={(e) => setEditingServer({ ...editingServer, backupFrequency: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-backup-retention">Backup Retention</label>
                <input
                  id="doc-backup-retention"
                  className="input"
                  disabled={!canEdit}
                  placeholder="e.g. 30 days"
                  value={editingServer.backupRetentionPeriod}
                  onChange={(e) =>
                    setEditingServer({ ...editingServer, backupRetentionPeriod: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-application-version">Application Version</label>
                <ApplicationVersionSelect
                  id="doc-application-version"
                  disabled={!canEdit}
                  value={editingServer.applicationVersion}
                  onChange={(applicationVersion) => setEditingServer({ ...editingServer, applicationVersion })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-spec-rag">Spec RAG</label>
                <Combobox
                  id="doc-spec-rag"
                  className="select"
                  disabled={!canEdit}
                  value={editingServer.hardwareSpecStatus}
                  onChange={(e) =>
                    setEditingServer({
                      ...editingServer,
                      hardwareSpecStatus: e.target.value as HealthStatus,
                    })
                  }
                >
                  <option value="Green">Green</option>
                  <option value="Amber">Amber</option>
                  <option value="Red">Red</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="doc-version-rag">Version RAG</label>
                <Combobox
                  id="doc-version-rag"
                  className="select"
                  disabled={!canEdit}
                  value={editingServer.applicationVersionStatus}
                  onChange={(e) =>
                    setEditingServer({
                      ...editingServer,
                      applicationVersionStatus: e.target.value as HealthStatus,
                    })
                  }
                >
                  <option value="Green">Green</option>
                  <option value="Amber">Amber</option>
                  <option value="Red">Red</option>
                </Combobox>
              </div>
              <div className="form-group full">
                <label htmlFor="doc-spec-comment">Spec Comment</label>
                <input
                  id="doc-spec-comment"
                  className="input"
                  disabled={!canEdit}
                  value={editingServer.hardwareSpecComment}
                  onChange={(e) =>
                    setEditingServer({ ...editingServer, hardwareSpecComment: e.target.value })
                  }
                />
              </div>
              <div className="form-group full">
                <label htmlFor="doc-version-comment">Version Comment</label>
                <input
                  id="doc-version-comment"
                  className="input"
                  disabled={!canEdit}
                  value={editingServer.applicationVersionComment}
                  onChange={(e) =>
                    setEditingServer({
                      ...editingServer,
                      applicationVersionComment: e.target.value,
                    })
                  }
                />
              </div>
            </div>
          </div>
          <div className="modal-footer" style={{ justifyContent: 'space-between' }}>
            <div>
              {editingServer.id && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => void downloadAgentConfig(editingServer, role)}
                >
                  <Download size={14} aria-hidden="true" /> Download Agent Config (.json)
                </button>
              )}
            </div>
            <div style={{ display: 'flex', gap: 8 }}>
              <button type="button" className="btn" onClick={() => setEditingServer(null)}>
                Cancel
              </button>
              {canEdit && (
                <button type="submit" className="btn btn-primary" disabled={savingServer}>
                  {savingServer ? 'Saving…' : editingServer.id ? 'Save Server' : 'Add Server'}
                </button>
              )}
            </div>
          </div>
        </form>
      </div>
    </div>
  );
};
