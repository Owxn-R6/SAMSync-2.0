import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Copy, Download, Flame, Trash2, X } from 'lucide-react';
import { useRole } from '../../auth/RoleContext';
import { ApplicationVersionSelect } from '../../components/ApplicationVersionSelect';
import { Combobox } from '../../components/Combobox';
import { MonitorSetupButton } from '../../components/MonitorSetupButton';
import { TypeNameToDeleteDialog } from '../../components/AccountLifecycleDialogs';
import { useToast } from '../../context/ToastContext';
import { ServerPanel } from './ServerPanel';
import type { Account, HealthStatus, MasterServer } from '../../types';
import {
  SPE_ENVIRONMENTS,
  agentConfigJson,
  downloadAgentConfig,
} from '../../utils/serverHealth';
import { SERVER_PURPOSES } from './shared';

interface Props {
  canEdit: boolean;
  editingServer: MasterServer;
  setEditingServer: (server: MasterServer | null) => void;
  savingServer: boolean;
  handleSaveServer: (e: React.FormEvent) => Promise<void>;
  accounts?: Account[];
  /** Offered to Admins only. */
  onDelete?: () => Promise<void>;
}

/** Adds or edits a Dedicated or shared SPE server. Servers save straight away, not with the document. */
export const ServerDrawer: React.FC<Props> = ({
  canEdit,
  editingServer,
  setEditingServer,
  savingServer,
  handleSaveServer,
  accounts,
  onDelete,
}) => {
  const { role } = useRole();
  const [savedAccountId] = useState(editingServer.accountId);
  const [savedName] = useState(editingServer.serverName);
  const [confirmingDelete, setConfirmingDelete] = useState(false);
  const linkedIds = editingServer.linkedAccountIds ?? [];
  const isSpe = editingServer.hostingType === 'SPE';
  const { showToast } = useToast();
  const copyConfig = async () => {
    try {
      await navigator.clipboard.writeText(await agentConfigJson(editingServer, role));
      showToast('Agent config copied');
    } catch {
      showToast('Could not copy. Download the file instead.', 'error');
    }
  };

  return (
    <>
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
        {editingServer.id && (
          <div className="srv-actions" role="group" aria-label="Agent config">
            <span className="srv-meta">Agent config</span>
            <button type="button" className="btn btn-sm" onClick={() => void downloadAgentConfig(editingServer, role)}>
              <Download size={14} aria-hidden="true" /> Download Agent Config (.json)
            </button>
            <button type="button" className="btn btn-sm" onClick={() => void copyConfig()}>
              <Copy size={14} aria-hidden="true" /> Copy
            </button>
            {canEdit && <MonitorSetupButton serverId={editingServer.id} serverName={editingServer.serverName} />}
          </div>
        )}
        <form onSubmit={handleSaveServer} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            {editingServer.id && (
              <>
                <ServerPanel server={editingServer} />
                {editingServer.impactedAccounts && editingServer.impactedAccounts.length > 0 && (
                  <section className="srv-section" aria-labelledby="srv-impacted">
                    <h4 id="srv-impacted">Impacted customers ({editingServer.impactedAccounts.length})</h4>
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                      {editingServer.impactedAccounts.map((acc) => (
                        <Link
                          key={acc.id}
                          to={`/accounts/${encodeURIComponent(acc.id)}`}
                          className={`badge ${acc.isHotCustomer ? 'badge-red' : 'badge-blue'}`}
                          onClick={() => setEditingServer(null)}
                        >
                          {acc.isHotCustomer && <Flame size={11} aria-label="Hot customer" />} {acc.name}
                        </Link>
                      ))}
                    </div>
                  </section>
                )}
                <h4 className="srv-form-title">Server details</h4>
              </>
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

              {isSpe && (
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
              )}
              {accounts ? (
                <div className="form-group">
                  <label htmlFor="doc-account-link">Customer</label>
                  <Combobox
                    id="doc-account-link"
                    className="select"
                    disabled={!canEdit}
                    value={editingServer.accountId}
                    onChange={(e) => {
                      const selected = accounts.find((a) => a.id === e.target.value);
                      // The customer being replaced was wrong, so its link goes too
                      const links = linkedIds.filter((id) => id !== editingServer.accountId);
                      setEditingServer({
                        ...editingServer,
                        accountId: e.target.value,
                        accountName: selected?.name ?? '',
                        linkedAccountIds: links,
                      });
                    }}
                  >
                    {!savedAccountId && <option value="">Unassigned</option>}
                    {accounts.map((acc) => (
                      <option key={acc.id} value={acc.id}>
                        {acc.name}
                      </option>
                    ))}
                  </Combobox>
                  {!editingServer.accountId && !isSpe && (
                    <span className="badge badge-amber">No customer set</span>
                  )}
                </div>
              ) : (
                <div className="form-group">
                  <label htmlFor="doc-owner-readonly-acc">Customer</label>
                  <input
                    id="doc-owner-readonly-acc"
                    className="input"
                    disabled
                    value={editingServer.accountName || 'Unassigned'}
                  />
                </div>
              )}
              {isSpe && accounts && (
                <div className="form-group full">
                  <label htmlFor="doc-linked-accounts">Linked customers</label>
                  <Combobox
                    id="doc-linked-accounts"
                    className="select"
                    disabled={!canEdit}
                    value=""
                    onChange={(e) => {
                      if (e.target.value) {
                        setEditingServer({ ...editingServer, linkedAccountIds: [...linkedIds, e.target.value] });
                      }
                    }}
                  >
                    <option value="">Add a customer…</option>
                    {accounts
                      .filter((a) => !linkedIds.includes(a.id))
                      .map((a) => (
                        <option key={a.id} value={a.id}>
                          {a.name}
                        </option>
                      ))}
                  </Combobox>
                  {linkedIds.length > 0 && (
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginTop: 6 }}>
                      {linkedIds.map((id) => {
                        const name = accounts.find((a) => a.id === id)?.name ?? 'Archived customer';
                        return (
                          <button
                            key={id}
                            type="button"
                            className="btn btn-sm"
                            disabled={!canEdit}
                            aria-label={`Remove ${name}`}
                            onClick={() =>
                              setEditingServer({ ...editingServer, linkedAccountIds: linkedIds.filter((x) => x !== id) })
                            }
                          >
                            {name} <X size={12} aria-hidden="true" />
                          </button>
                        );
                      })}
                    </div>
                  )}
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
            <div style={{ display: 'flex', gap: 8 }}>
              {editingServer.id && onDelete && role === 'Admin' && (
                <button type="button" className="btn btn-danger" onClick={() => setConfirmingDelete(true)}>
                  <Trash2 size={14} aria-hidden="true" /> Delete server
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
    {confirmingDelete && onDelete && (
      <TypeNameToDeleteDialog
        name={savedName}
        confirmLabel="Delete server"
        onConfirm={onDelete}
        onClose={() => setConfirmingDelete(false)}
      >
        The server, its check-in history and its customer links are deleted for good. A monitor still installed that
        is set up with a customer&apos;s account ID and no server ID will register it again on its next check-in. One set
        up with this server ID is refused instead. To stop it for good, uninstall the monitor or revoke its API client.
      </TypeNameToDeleteDialog>
    )}
    </>
  );
};
