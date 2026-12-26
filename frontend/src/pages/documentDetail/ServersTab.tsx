import React from 'react';
import { Plus } from 'lucide-react';
import type { HealthStatus, MasterServer, SamDocument, ServerFolderStatus } from '../../types';
import { newServer, ragBadge } from './shared';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  linkedServers: MasterServer[];
  setEditingServer: (server: MasterServer) => void;
}

const STALE_MINUTES = 15;
const OFFLINE_MINUTES = 30;

function formatCheckIn(iso?: string | null): { text: string; state: 'Live' | 'Stale' | 'Offline' | null } {
  if (!iso) return { text: 'No check-in', state: null };
  const parsed = Date.parse(iso);
  if (Number.isNaN(parsed)) return { text: 'No check-in', state: null };
  const ageMin = Math.max(0, Math.floor((Date.now() - parsed) / 60_000));
  const label = ageMin < 1 ? 'Just now' : ageMin < 60 ? `${ageMin}m ago` : `${Math.floor(ageMin / 60)}h ago`;
  if (ageMin > OFFLINE_MINUTES) return { text: label, state: 'Offline' };
  if (ageMin > STALE_MINUTES) return { text: label, state: 'Stale' };
  return { text: label, state: 'Live' };
}

function worstStatus(items: { status: HealthStatus }[]): HealthStatus {
  if (items.some((x) => x.status === 'Red')) return 'Red';
  if (items.some((x) => x.status === 'Amber')) return 'Amber';
  return 'Green';
}

function folderSummary(folders?: ServerFolderStatus[] | null) {
  if (!folders || folders.length === 0) return null;
  const totalFiles = folders.reduce((sum, f) => sum + f.fileCount, 0);
  const alerts = folders.filter((f) => f.status !== 'Green').length;
  return {
    status: worstStatus(folders),
    label: alerts > 0 ? `${alerts} alert · ${totalFiles} files` : `${folders.length} ok · ${totalFiles} files`,
  };
}

/** The customer's servers; editing happens in ServerDrawer. */
export const ServersTab: React.FC<Props> = ({ draft, canEdit, linkedServers, setEditingServer }) => (
  <div className="card">
    <div className="card-header">
      <h3>Server List ({linkedServers.length})</h3>
      {canEdit && (
        <button className="btn btn-primary" onClick={() => setEditingServer(newServer(draft))}>
          <Plus size={14} /> Add Server
        </button>
      )}
    </div>
    <div className="card-body">
      <table className="data-table">
        <thead>
          <tr>
            <th>Server Name</th>
            <th>Purpose</th>
            <th>App Version</th>
            <th>OS</th>
            <th>Spec / Version RAG</th>
            <th>Monitor</th>
            <th>Folders</th>
            <th>Database</th>
            <th>Backup</th>
          </tr>
        </thead>
        <tbody>
          {linkedServers.map((s) => {
            const checkIn = formatCheckIn(s.lastTelemetryAt);
            const folders = folderSummary(s.folders);
            return (
              <tr
                key={s.id}
                className="clickable"
                onClick={() => setEditingServer({ ...s })}
              >
                <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                  <button type="button" className="table-link">{s.serverName}</button>
                </td>
                <td>{s.purpose}</td>
                <td>{s.applicationVersion}</td>
                <td>{s.operatingSystem}</td>
                <td>
                  <span className={`badge ${ragBadge(s.hardwareSpecStatus)}`}>
                    Spec: {s.hardwareSpecStatus}
                  </span>{' '}
                  <span className={`badge ${ragBadge(s.applicationVersionStatus)}`}>
                    Ver: {s.applicationVersionStatus}
                  </span>
                </td>
                <td>
                  {s.monitorRag ? (
                    <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                      <span>
                        <span className={`badge ${ragBadge(s.monitorRag)}`}>{s.monitorRag}</span>
                        {checkIn.state && checkIn.state !== 'Live' && (
                          <>
                            {' '}
                            <span className={`badge ${checkIn.state === 'Offline' ? 'badge-red' : 'badge-amber'}`}>
                              {checkIn.state}
                            </span>
                          </>
                        )}
                      </span>
                      <span style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{checkIn.text}</span>
                    </div>
                  ) : (
                    <span className="badge badge-gray">Not monitored</span>
                  )}
                </td>
                <td>
                  {folders ? (
                    <span className={`badge ${ragBadge(folders.status)}`}>{folders.label}</span>
                  ) : (
                    <span style={{ color: 'var(--text-secondary)' }}>—</span>
                  )}
                </td>
                <td>
                  {s.database ? (
                    <span className={`badge ${ragBadge(s.database.status)}`}>
                      {s.database.reachable
                        ? `Online${s.database.latencyMs != null ? ` (${s.database.latencyMs} ms)` : ''}`
                        : 'Unreachable'}
                    </span>
                  ) : (
                    <span style={{ color: 'var(--text-secondary)' }}>—</span>
                  )}
                </td>
                <td>{s.backupMethod}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  </div>
);
