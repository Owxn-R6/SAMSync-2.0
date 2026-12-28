import React, { useEffect, useState, useCallback } from 'react';
import { Play, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { RuleBuilder } from '../components/RuleBuilder';
import { RuleHistory } from '../components/RuleHistory';
import { RunRuleDialog } from '../components/RunRuleDialog';
import { TabPanel, Tabs } from '../components/Tabs';
import { useTabParam } from '../hooks/useTabParam';
import { confirmDialog } from '../utils/confirmDialog';
import { describeSchedule } from '../utils/ruleBuilder';
import { appLabel } from '../utils/appLabel';
import { AutomationJobRun, AutomationRule, SyncWatermark } from '../types';

interface AutomationPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

export const AutomationPage: React.FC<AutomationPageProps> = ({ onToast }) => {
  const [tab, setTab] = useTabParam(['rules', 'runs']);
  const [appFilter, setAppFilter] = useState<'all' | 'samsync' | 'orbit'>('all');
  const [engineConfigured, setEngineConfigured] = useState(false);
  // Issue #29: set when the engine didn't answer and the page shows what the database has instead
  const [engineError, setEngineError] = useState<string | null>(null);
  const [rules, setRules] = useState<AutomationRule[]>([]);
  const [runs, setRuns] = useState<AutomationJobRun[]>([]);
  const [watermarks, setWatermarks] = useState<SyncWatermark[]>([]);
  const [loading, setLoading] = useState(true);

  // 'new' for a new rule, a rule to edit it, null when closed
  const [editing, setEditing] = useState<AutomationRule | 'new' | null>(null);
  const [historyOf, setHistoryOf] = useState<AutomationRule | null>(null);
  const [running, setRunning] = useState<AutomationRule | null>(null);

  const fetchOverview = useCallback(
    () =>
      adminApi.get<{
        engineConfigured: boolean;
        engineError?: string | null;
        rules: AutomationRule[];
        runs: AutomationJobRun[];
        watermarks: SyncWatermark[];
      }>('/api/automation/overview')
        .then((res) => {
          setEngineConfigured(res.engineConfigured);
          setEngineError(res.engineError ?? null);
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

  const handleDelete = async (rule: AutomationRule) => {
    if (!(await confirmDialog({ title: `Delete custom rule "${rule.name}"?`, confirmLabel: 'Delete' }))) return;
    try {
      await adminApi.del(`/api/automation/rules/${rule.id}`);
      onToast(`Deleted "${rule.name}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  const filteredRules = rules.filter((r) => appFilter === 'all' || r.targetApp.toLowerCase() === appFilter);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Automation</h1>
          <p>Rules and jobs for Sync and ORBIT: on a schedule, when something happens in the app, or run by hand.</p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn" onClick={() => void load()}>
            <RefreshCw size={14} />
            <span>Refresh</span>
          </button>
          <button type="button" className="btn btn-primary" onClick={() => setEditing('new')}>
            <Plus size={14} />
            <span>New Rule</span>
          </button>
        </div>
      </div>

      <Tabs
        label="Automation"
        active={tab}
        onChange={setTab}
        tabs={[
          { id: 'rules', label: `Automation Rules (${rules.length})` },
          { id: 'runs', label: `Job Runs & Watermarks (${runs.length})` },
        ]}
      />

      <TabPanel tab={tab}>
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
                  {f === 'all' ? 'All Apps' : f === 'orbit' ? 'ORBIT' : appLabel(f)}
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
                    <td><span className="pill pill-info">{appLabel(rule.targetApp)}</span></td>
                    <td className="mono">{rule.jobKey}</td>
                    <td className="mono">{describeSchedule(rule)}</td>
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
                        {rule.triggerType !== 'Api' && <button type="button" className="btn btn-sm" onClick={() => setRunning(rule)} title="Run now" aria-label="Run now"><Play size={13} /></button>}
                        <button type="button" className="btn btn-sm" onClick={() => setEditing(rule)}>Edit</button>
                        <button type="button" className="btn btn-sm" onClick={() => setHistoryOf(rule)}>History</button>
                        <button type="button" className="btn btn-sm" onClick={() => void handleToggle(rule)}>
                          {rule.isEnabled ? 'Pause' : 'Enable'}
                        </button>
                        {!rule.isBuiltIn && (
                          <button type="button" className="btn btn-sm btn-danger" onClick={() => void handleDelete(rule)} title="Delete rule" aria-label="Delete rule">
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
                      <td><span className="pill pill-info">{appLabel(run.targetApp)}</span></td>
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

      </TabPanel>

      {editing && (
        <RuleBuilder
          rule={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => {
            setEditing(null);
            void load();
          }}
          onToast={onToast}
        />
      )}
      {historyOf && <RuleHistory rule={historyOf} onClose={() => setHistoryOf(null)} />}
      {running && (
        <RunRuleDialog
          rule={running}
          onClose={() => setRunning(null)}
          onRan={() => {
            setRunning(null);
            void load();
          }}
          onToast={onToast}
        />
      )}
    </div>
  );
};
