import React from 'react';
import { Plus } from 'lucide-react';
import type { MasterServer, SamDocument } from '../../types';
import { newServer, ragBadge } from './shared';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  linkedServers: MasterServer[];
  setEditingServer: (server: MasterServer) => void;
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
            <th>Backup</th>
          </tr>
        </thead>
        <tbody>
          {linkedServers.map((s) => (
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
              <td>{s.backupMethod}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  </div>
);
