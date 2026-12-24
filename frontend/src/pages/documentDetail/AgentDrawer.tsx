import React from 'react';
import { X } from 'lucide-react';
import type { DocumentAgent } from '../../types';
import { AGENT_TEXT_FIELDS, upsertById, type DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props extends DocTabProps {
  addingAgent: DocumentAgent;
  setAddingAgent: (agent: DocumentAgent | null) => void;
}

/** Adds or edits a Snow agent in the draft. */
export const AgentDrawer: React.FC<Props> = ({ draft, canEdit, patch, addingAgent, setAddingAgent }) => {
  const handleSaveAgent = (e: React.FormEvent) => {
    e.preventDefault();
    if (!addingAgent.agentName.trim() || !canEdit) return;
    patch({ agents: upsertById(draft.agents, addingAgent) });
    setAddingAgent(null);
  };

  return (
    <div className="overlay" data-dismiss onClick={() => setAddingAgent(null)}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>{draft.agents.some((a) => a.id === addingAgent.id) ? 'Edit Snow Agent' : 'New Snow Agent'}</h3>
          <button className="btn-icon" aria-label="Close" onClick={() => setAddingAgent(null)}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={handleSaveAgent} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            <div className="form-grid">
              <div className="form-group full">
                <label htmlFor="doc-agent-name">Agent Name *</label>
                <input id="doc-agent-name"
                  className="input"
                  required
                  value={addingAgent.agentName}
                  onChange={(e) => setAddingAgent({ ...addingAgent, agentName: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-operating-system-2">Operating System</label>
                <Combobox id="doc-operating-system-2"
                  className="select"
                  value={addingAgent.operatingSystem}
                  onChange={(e) =>
                    setAddingAgent({
                      ...addingAgent,
                      operatingSystem: e.target.value as DocumentAgent['operatingSystem'],
                    })
                  }
                >
                  <option value="Windows">Windows</option>
                  <option value="Mac">Mac</option>
                  <option value="Linux">Linux</option>
                  <option value="Unix">Unix</option>
                  <option value="Other">Other</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="doc-agent-version">Agent Version</label>
                <input id="doc-agent-version"
                  className="input"
                  value={addingAgent.agentVersion}
                  onChange={(e) =>
                    setAddingAgent({ ...addingAgent, agentVersion: e.target.value })
                  }
                />
              </div>
              <div className="form-group full">
                <label htmlFor="doc-endpoint-address">Endpoint Address</label>
                <input id="doc-endpoint-address"
                  className="input"
                  value={addingAgent.endpointAddress}
                  onChange={(e) =>
                    setAddingAgent({ ...addingAgent, endpointAddress: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="agent-logging">Logging Level</label>
                <input
                  id="agent-logging"
                  className="input"
                  value={addingAgent.loggingLevel}
                  onChange={(e) => setAddingAgent({ ...addingAgent, loggingLevel: e.target.value })}
                />
              </div>
              <label className="toggle-item">
                <span>SaaS / Cloud App Metering</span>
                <input
                  type="checkbox"
                  checked={addingAgent.cloudAppMetering}
                  onChange={(e) => setAddingAgent({ ...addingAgent, cloudAppMetering: e.target.checked })}
                />
              </label>
              {AGENT_TEXT_FIELDS.map(([key, label]) => (
                <div className="form-group" key={key}>
                  <label htmlFor={`agent-${key}`}>{label}</label>
                  <input
                    id={`agent-${key}`}
                    className="input"
                    value={(addingAgent[key] as string | undefined) ?? ''}
                    onChange={(e) => setAddingAgent({ ...addingAgent, [key]: e.target.value })}
                  />
                </div>
              ))}
              <label className="toggle-item">
                <span>SSL Verify</span>
                <input
                  type="checkbox"
                  checked={addingAgent.sslVerify ?? false}
                  onChange={(e) => setAddingAgent({ ...addingAgent, sslVerify: e.target.checked })}
                />
              </label>
              <div className="form-group">
                <label htmlFor="agent-installations">Deployed Installations</label>
                <input
                  id="agent-installations"
                  className="input"
                  type="number"
                  min={0}
                  value={addingAgent.installationsCount ?? ''}
                  onChange={(e) =>
                    setAddingAgent({
                      ...addingAgent,
                      installationsCount: e.target.value === '' ? undefined : Number(e.target.value),
                    })
                  }
                />
              </div>
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={() => setAddingAgent(null)}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary">
              {draft.agents.some((a) => a.id === addingAgent.id) ? 'Save Agent' : 'Add Agent'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
