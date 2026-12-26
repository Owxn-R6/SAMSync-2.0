import React from 'react';
import { Download, Plus } from 'lucide-react';
import { useRole } from '../../auth/RoleContext';
import type { HealthStatus, MasterServer, SamDocument, ServerFolderStatus } from '../../types';
import {
  describeServerIssues,
  downloadAgentConfig,
  formatCheckInAge,
  ragBadgeClass,
} from '../../utils/serverHealth';
import { newServer } from './shared';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  linkedServers: MasterServer[];
  setEditingServer: (server: MasterServer) => void;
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

/** The customer's servers (Dedicated and shared SPE); editing happens in ServerDrawer. */
export const ServersTab: React.FC<Props> = ({ draft, canEdit, linkedServers, setEditingServer }) => {
  const { role } = useRole();

  return (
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
              <th>Hosting</th>
              <th>Purpose</th>
              <th>App Version</th>
              <th>OS</th>
              <th>Spec / Version RAG</th>
              <th>Monitor</th>
              <th>Folders</th>
              <th>Database</th>
              <th>Backup</th>
              <th>Config</th>
            </tr>
          </thead>
          <tbody>
            {linkedServers.map((s) => {
              const checkIn = formatCheckInAge(s.lastTelemetryAt);
              const folders = folderSummary(s.folders);
              const issues = describeServerIssues(s);
              const isSpe = s.hostingType === 'SPE';
              return (
                <tr
                  key={s.id}
                  className="clickable"
                  onClick={() => setEditingServer({ ...s })}
                >
                  <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                    <button type="button" className="table-link">{s.serverName}</button>
                    {issues.length > 0 && (
                      <div style={{ marginTop: 2 }}>
                        <span className="badge badge-red">{issues.length} alert{issues.length === 1 ? '' : 's'}</span>
                      </div>
                    )}
                  </td>
                  <td>
                    {isSpe ? (
                      <span className="badge badge-blue">
                        {s.speEnvironment ? `SPE ${s.speEnvironment}` : 'SPE'}
                      </span>
                    ) : (
                      <span className="badge badge-gray">Dedicated</span>
                    )}
                  </td>
                  <td>{s.purpose}</td>
                  <td>{s.applicationVersion}</td>
                  <td>{s.operatingSystem}</td>
                  <td>
                    <span className={`badge ${ragBadgeClass(s.hardwareSpecStatus)}`}>
                      Spec: {s.hardwareSpecStatus}
                    </span>{' '}
                    <span className={`badge ${ragBadgeClass(s.applicationVersionStatus)}`}>
                      Ver: {s.applicationVersionStatus}
                    </span>
                  </td>
                  <td>
                    {s.monitorRag ? (
                      <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                        <span>
                          <span className={`badge ${ragBadgeClass(s.monitorRag)}`}>{s.monitorRag}</span>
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
                      <span className={`badge ${ragBadgeClass(folders.status)}`}>{folders.label}</span>
                    ) : (
                      <span style={{ color: 'var(--text-secondary)' }}>—</span>
                    )}
                  </td>
                  <td>
                    {s.database ? (
                      <span className={`badge ${ragBadgeClass(s.database.status)}`}>
                        {s.database.reachable
                          ? `Online${s.database.latencyMs != null ? ` (${s.database.latencyMs} ms)` : ''}`
                          : 'Unreachable'}
                      </span>
                    ) : (
                      <span style={{ color: 'var(--text-secondary)' }}>—</span>
                    )}
                  </td>
                  <td>{s.backupMethod}</td>
                  <td>
                    {s.id ? (
                      <button
                        type="button"
                        className="btn btn-sm"
                        title={`Download monitor config for ${s.serverName}`}
                        onClick={(e) => {
                          e.stopPropagation();
                          void downloadAgentConfig(s, role);
                        }}
                      >
                        <Download size={13} aria-hidden="true" /> Config
                      </button>
                    ) : (
                      '—'
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
};
