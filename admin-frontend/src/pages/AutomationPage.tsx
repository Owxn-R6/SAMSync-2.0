import React, { useEffect, useState, useCallback } from 'react';
import { ExternalLink, GitBranch, Play, Plus, RefreshCw, Trash2, X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { AutomationJobRun, AutomationRule, SyncWatermark } from '../types';

interface AutomationPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

export const AutomationPage: React.FC<AutomationPageProps> = ({ onToast }) => {
  const [tab, setTab] = useState<'rules' | 'runs' | 'visual'>('rules');
  const [appFilter, setAppFilter] = useState<'all' | 'samsync' | 'orbit'>('all');
  const [engineConfigured, setEngineConfigured] = useState(false);
  // Issue #29: set when the engine didn't answer and the page shows what the database has instead
  const [engineError, setEngineError] = useState<string | null>(null);
  const [visualWorkflowUrl, setVisualWorkflowUrl] = useState<string | null>(null);
  const [rules, setRules] = useState<AutomationRule[]>([]);
  const [runs, setRuns] = useState<AutomationJobRun[]>([]);
  const [watermarks, setWatermarks] = useState<SyncWatermark[]>([]);
  const [loading, setLoading] = useState(true);

  const [modalOpen, setModalOpen] = useState(false);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [targetApp, setTargetApp] = useState('samsync');
  const [jobKey, setJobKey] = useState('custom.rule');
  const [triggerType, setTriggerType] = useState('Schedule');
  const [intervalMinutes, setIntervalMinutes] = useState(60);

  const fetchOverview = useCallback(
    () =>
      adminApi.get<{
        engineConfigured: boolean;
        engineError?: string | null;
        visualWorkflowUrl: string | null;
        rules: AutomationRule[];
        runs: AutomationJobRun[];
        watermarks: SyncWatermark[];
      }>('/api/automation/overview')
        .then((res) => {
          setEngineConfigured(res.engineConfigured);
          setEngineError(res.engineError ?? null);
          setVisualWorkflowUrl(res.visualWorkflowUrl);
          setRules(res.rules ?? []);
          setRuns(res.runs ?? []);
          setWatermarks(res.watermarks ?? []);
        })
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load automation overview.', 'error'))
        .finally(() => setLoading(false)),
    [onToast]
  );
  const load = () => {
    setLoading(true);
    return fetchOverview();
  };

  const reconnects = useReconnectCount();
  useEffect(() => {
    void fetchOverview();
  }, [fetchOverview, reconnects]);

  const handleToggle = async (rule: AutomationRule) => {
    try {
      await adminApi.post(`/api/automation/rules/${rule.id}/toggle`);
      onToast(`${rule.isEnabled ? 'Paused' : 'Enabled'} "${rule.name}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Toggle failed.', 'error');
    }
  };

  const handleRun = async (rule: AutomationRule) => {
    try {
      await adminApi.post(`/api/automation/rules/${rule.id}/run`);
      onToast(`Triggered "${rule.name}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Run failed.', 'error');
    }
  };

  const handleDelete = async (rule: AutomationRule) => {
    if (!window.confirm(`Delete custom rule "${rule.name}"?`)) return;
    try {
      await adminApi.del(`/api/automation/rules/${rule.id}`);
      onToast(`Deleted "${rule.name}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      await adminApi.post('/api/automation/rules', {
        name,
        description,
        targetApp,
        jobKey,
        triggerType,
        scheduleIntervalMinutes: intervalMinutes,
        triggerEventType: null,
        conditionsJson: '{}',
        actionsJson: '[]',
        isEnabled: true,
      });
      setModalOpen(false);
      setName('');
      setDescription('');
      onToast('Created automation rule');
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Create failed.', 'error');
    }
  };

  const filteredRules = rules.filter((r) => appFilter === 'all' || r.targetApp.toLowerCase() === appFilter);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Automation &amp; Visual Workflows (n8n)</h1>
          <p>Shared `SamSync.Automation` scheduler (`samsync` + `orbit` jobs) and `ca-n8n` visual orchestration.</p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn" onClick={() => void load()}>
            <RefreshCw size={14} />
            <span>Refresh</span>
          </button>
          <button type="button" className="btn btn-primary" onClick={() => setModalOpen(true)}>
            <Plus size={14} />
            <span>New Rule</span>
          </button>
        </div>
      </div>

      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'rules' ? 'active' : ''}`} onClick={() => setTab('rules')}>
          Automation Rules ({rules.length})
        </button>
        <button type="button" className={`tab-btn ${tab === 'runs' ? 'active' : ''}`} onClick={() => setTab('runs')}>
          Job Runs &amp; Watermarks ({runs.length})
        </button>
        <button type="button" className={`tab-btn ${tab === 'visual' ? 'active' : ''}`} onClick={() => setTab('visual')}>
          Visual Workflows (n8n)
        </button>
      </div>

      {tab === 'rules' && (
        <div className="card">
          <div className="card-header">
            <div style={{ display: 'flex', gap: 6 }}>
              {(['all', 'samsync', 'orbit'] as const).map((f) => (
                <button
                  key={f}
                  type="button"
                  className={`btn btn-sm ${appFilter === f ? 'btn-primary' : ''}`}
                  onClick={() => setAppFilter(f)}
                >
                  {f === 'all' ? 'All Apps' : f.toUpperCase()}
                </button>
              ))}
            </div>
            <span
              className={`pill ${engineConfigured && !engineError ? 'pill-green' : 'pill-amber'}`}
              title={engineError ? `ca-auto-engine didn't answer: ${engineError}` : undefined}
            >
              Engine:{' '}
              {engineError
                ? "Not answering, showing what's saved"
                : engineConfigured
                  ? 'ca-auto-engine Connected'
                  : 'Fallback / Demo'}
            </span>
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Rule</th>
                  <th>App</th>
                  <th>Job Key</th>
                  <th>Schedule</th>
                  <th>Last Run</th>
                  <th>Status</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {loading && <tr><td colSpan={7} style={{ color: 'var(--muted)' }}>Loading rules...</td></tr>}
                {!loading && filteredRules.map((rule) => (
                  <tr key={rule.id}>
                    <td>
                      <strong>{rule.name}</strong>
                      {rule.description && <div style={{ fontSize: 12, color: 'var(--muted)' }}>{rule.description}</div>}
                    </td>
                    <td><span className="pill pill-info">{rule.targetApp}</span></td>
                    <td className="mono">{rule.jobKey}</td>
                    <td className="mono">{rule.triggerType === 'Schedule' ? `Every ${rule.scheduleIntervalMinutes}m` : rule.triggerType}</td>
                    <td className="mono" style={{ fontSize: 12 }}>
                      {rule.lastRunAt ? `${new Date(rule.lastRunAt).toLocaleString()} (${rule.lastRunStatus ?? '—'})` : 'Never'}
                    </td>
                    <td>
                      <span className={`pill ${rule.isEnabled ? 'pill-green' : 'pill-muted'}`}>
                        {rule.isEnabled ? 'Enabled' : 'Paused'}
                      </span>
                    </td>
                    <td>
                      <div style={{ display: 'flex', gap: 6 }}>
                        <button type="button" className="btn btn-sm" onClick={() => void handleRun(rule)} title="Run now"><Play size={13} /></button>
                        <button type="button" className="btn btn-sm" onClick={() => void handleToggle(rule)}>
                          {rule.isEnabled ? 'Pause' : 'Enable'}
                        </button>
                        {!rule.isBuiltIn && (
                          <button type="button" className="btn btn-sm btn-danger" onClick={() => void handleDelete(rule)} title="Delete rule">
                            <Trash2 size={13} />
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'runs' && (
        <div style={{ display: 'grid', gap: 16 }}>
          <div className="card">
            <div className="card-header"><h2 className="card-title">Recent Job Executions</h2></div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Job</th>
                    <th>App</th>
                    <th>Trigger</th>
                    <th>Status</th>
                    <th>Started</th>
                    <th>Summary</th>
                  </tr>
                </thead>
                <tbody>
                  {runs.map((run) => (
                    <tr key={run.id}>
                      <td className="mono">{run.jobName}</td>
                      <td><span className="pill pill-info">{run.targetApp}</span></td>
                      <td>{run.triggerSource}</td>
                      <td><span className={`pill ${run.status === 'Succeeded' ? 'pill-green' : 'pill-amber'}`}>{run.status}</span></td>
                      <td className="mono">{new Date(run.startedAt).toLocaleString()}</td>
                      <td className="mono" style={{ fontSize: 12 }}>{run.summaryJson}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-header"><h2 className="card-title">Integration Sync Watermarks</h2></div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Integration</th>
                    <th>Status</th>
                    <th>Last Success</th>
                    <th>Retrieved</th>
                    <th>Upserted</th>
                  </tr>
                </thead>
                <tbody>
                  {watermarks.length === 0 && <tr><td colSpan={5} style={{ color: 'var(--muted)' }}>No watermarks recorded.</td></tr>}
                  {watermarks.map((w) => (
                    <tr key={w.id}>
                      <td><strong>{w.integrationName}</strong></td>
                      <td><span className="pill pill-muted">{w.status}</span></td>
                      <td className="mono">{w.lastSuccessfulSyncAt ? new Date(w.lastSuccessfulSyncAt).toLocaleString() : '—'}</td>
                      <td className="tabular">{w.retrievedRecordCount}</td>
                      <td className="tabular">{w.upsertedRecordCount}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {tab === 'visual' && (
        <div className="card">
          <div className="card-header">
            <h2 className="card-title">
              <GitBranch size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />
              n8n Community Edition Visual Workflow Server
            </h2>
            {visualWorkflowUrl && (
              <a href={visualWorkflowUrl} target="_blank" rel="noreferrer" className="btn btn-primary">
                <span>Launch n8n Workspace</span>
                <ExternalLink size={14} />
              </a>
            )}
          </div>
          {visualWorkflowUrl ? (
            <div className="banner banner-info">
              n8n is configured at <code className="mono">{visualWorkflowUrl}</code> behind Softcat VPN ingress. Use API credentials from the{' '}
              <strong>API Access</strong> tab (`X-Client-Id` / `X-Client-Secret`) when wiring n8n HTTP Request nodes against SAMSync or ORBIT.
            </div>
          ) : (
            <div className="banner banner-warn">
              <code>VISUAL_WORKFLOW_URL</code> is not set in this environment. Deploy <code>ca-n8n-{'{env}'}</code> via Bicep with{' '}
              <code>enableVisualWorkflow = true</code> to enable direct launch.
            </div>
          )}
        </div>
      )}

      {modalOpen && (
        <div className="modal-backdrop">
          <div className="modal">
            <div className="modal-header">
              <h2>Create Automation Rule</h2>
              <button type="button" className="btn btn-sm" onClick={() => setModalOpen(false)} aria-label="Close"><X size={14} /></button>
            </div>
            <form onSubmit={(e) => void handleCreate(e)}>
              <div className="form-grid">
                <div className="field">
                  <label>Rule Name</label>
                  <input aria-label="Rule Name" type="text" required value={name} onChange={(e) => setName(e.target.value)} />
                </div>
                <div className="field">
                  <label>Target App</label>
                  <select aria-label="Target App" value={targetApp} onChange={(e) => setTargetApp(e.target.value)}>
                    <option value="samsync">samsync</option>
                    <option value="orbit">orbit</option>
                    <option value="platform">platform</option>
                  </select>
                </div>
                <div className="field">
                  <label>Job Key</label>
                  <input aria-label="Job Key" type="text" required value={jobKey} onChange={(e) => setJobKey(e.target.value)} />
                </div>
                <div className="field">
                  <label>Trigger Type</label>
                  <select aria-label="Trigger Type" value={triggerType} onChange={(e) => setTriggerType(e.target.value)}>
                    <option value="Schedule">Schedule</option>
                    <option value="Event">Event</option>
                  </select>
                </div>
                <div className="field">
                  <label>Interval (Minutes)</label>
                  <input aria-label="Interval (Minutes)" type="number" min={5} value={intervalMinutes} onChange={(e) => setIntervalMinutes(Number(e.target.value))} />
                </div>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label>Description</label>
                  <input aria-label="Description" type="text" value={description} onChange={(e) => setDescription(e.target.value)} />
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setModalOpen(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Create Rule</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
