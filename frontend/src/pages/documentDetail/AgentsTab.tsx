import React from 'react';
import { Plus } from 'lucide-react';
import type { DocumentAgent, SamDocument } from '../../types';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  setAddingAgent: (agent: DocumentAgent) => void;
}

/** Snow agents; editing happens in AgentDrawer. */
export const AgentsTab: React.FC<Props> = ({ draft, canEdit, setAddingAgent }) => (
  <div className="card">
    <div className="card-header">
      <h3>Snow Agents ({draft.agents.length})</h3>
      {canEdit && (
        <button
          className="btn btn-primary"
          onClick={() =>
            setAddingAgent({
              id: `agt-${Date.now()}`,
              agentName: '',
              operatingSystem: 'Windows',
              endpointAddress: '',
              agentVersion: '7.1.0',
              loggingLevel: 'Info',
              cloudAppMetering: true,
            })
          }
        >
          <Plus size={14} /> New Agent
        </button>
      )}
    </div>
    <div className="card-body">
      <table className="data-table">
        <thead>
          <tr>
            <th>Agent Name</th>
            <th>Operating System</th>
            <th>Endpoint Address</th>
            <th>Version</th>
            <th>Cloud App Metering</th>
          </tr>
        </thead>
        <tbody>
          {draft.agents.map((a) => (
            <tr
              key={a.id}
              className={canEdit ? 'clickable' : undefined}
              onClick={() => canEdit && setAddingAgent({ ...a })}
            >
              <td style={{ fontWeight: 600 }}>
                {canEdit ? <button type="button" className="table-link">{a.agentName}</button> : a.agentName}
              </td>
              <td>{a.operatingSystem}</td>
              <td>{a.endpointAddress}</td>
              <td>{a.agentVersion}</td>
              <td>{a.cloudAppMetering ? 'Yes' : 'No'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  </div>
);
