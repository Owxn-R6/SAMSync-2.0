import React from 'react';
import { X } from 'lucide-react';
import { ApplicationVersionSelect } from '../../components/ApplicationVersionSelect';
import type { HealthStatus, MasterServer } from '../../types';
import { SERVER_PURPOSES } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props {
  canEdit: boolean;
  editingServer: MasterServer;
  setEditingServer: (server: MasterServer | null) => void;
  savingServer: boolean;
  handleSaveServer: (e: React.FormEvent) => Promise<void>;
}

/** Adds or edits one of the customer's servers. Servers save straight away, not with the document. */
export const ServerDrawer: React.FC<Props> = ({
  canEdit,
  editingServer,
  setEditingServer,
  savingServer,
  handleSaveServer,
}) => (
  <div className="overlay" data-dismiss onClick={() => setEditingServer(null)}>
    <div className="drawer" onClick={(e) => e.stopPropagation()}>
      <div className="drawer-header">
        <h3>{editingServer.id ? editingServer.serverName : 'Add Server'}</h3>
        <button className="btn-icon" aria-label="Close" onClick={() => setEditingServer(null)}>
          <X size={18} />
        </button>
      </div>
      <form onSubmit={handleSaveServer} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
        <div className="drawer-body">
          <div className="form-grid">
            <div className="form-group full">
              <label htmlFor="doc-server-name">Server Name</label>
              <input id="doc-server-name"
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
              <label htmlFor="doc-owner">Owner</label>
              <Combobox id="doc-owner"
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
              <Combobox id="doc-purpose"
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
              <input id="doc-operating-system"
                className="input"
                disabled={!canEdit}
                value={editingServer.operatingSystem}
                onChange={(e) => setEditingServer({ ...editingServer, operatingSystem: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-cpu">CPU</label>
              <input id="doc-cpu"
                className="input"
                disabled={!canEdit}
                placeholder="e.g. 8 vCPU"
                value={editingServer.cpuSpec}
                onChange={(e) => setEditingServer({ ...editingServer, cpuSpec: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-ram-gb">RAM (GB)</label>
              <input id="doc-ram-gb"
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
              <input id="doc-disk-storage"
                className="input"
                disabled={!canEdit}
                placeholder="e.g. C: 120 GB, D: 500 GB"
                value={editingServer.diskStorageSummary}
                onChange={(e) => setEditingServer({ ...editingServer, diskStorageSummary: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-backup-method">Backup Method</label>
              <Combobox id="doc-backup-method"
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
              <input id="doc-backup-frequency"
                className="input"
                disabled={!canEdit}
                placeholder="e.g. Daily"
                value={editingServer.backupFrequency}
                onChange={(e) => setEditingServer({ ...editingServer, backupFrequency: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-backup-retention">Backup Retention</label>
              <input id="doc-backup-retention"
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
              <Combobox id="doc-spec-rag"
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
              <Combobox id="doc-version-rag"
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
              <input id="doc-spec-comment"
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
              <input id="doc-version-comment"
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
        <div className="modal-footer">
          <button type="button" className="btn" onClick={() => setEditingServer(null)}>
            Cancel
          </button>
          {canEdit && (
            <button type="submit" className="btn btn-primary" disabled={savingServer}>
              {savingServer ? 'Saving…' : editingServer.id ? 'Save Server' : 'Add Server'}
            </button>
          )}
        </div>
      </form>
    </div>
  </div>
);
