import React, { useCallback, useEffect, useState } from 'react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { appLabel } from '../utils/appLabel';
import { AutomationJobRun, SyncWatermark } from '../types';

interface RunHistoryProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
  /** Goes up when the page's Refresh is pressed. */
  refresh: number;
}

/** The row a table shows until its first load answers, and after a load that failed. */
export const LoadRow: React.FC<{ cols: number; failed: boolean; loading: boolean; onRetry: () => void }> = ({ cols, failed, loading, onRetry }) =>
  failed ? (
    <tr>
      <td colSpan={cols} style={{ color: 'var(--muted)' }}>
        It didn&apos;t load. <button type="button" className="btn btn-sm" onClick={onRetry}>Retry</button>
      </td>
    </tr>
  ) : loading ? (
    <tr><td colSpan={cols} style={{ color: 'var(--muted)' }}>Loading…</td></tr>
  ) : null;

export const RunHistory: React.FC<RunHistoryProps> = ({ onToast, refresh }) => {
  const [runs, setRuns] = useState<AutomationJobRun[]>([]);
  const [watermarks, setWatermarks] = useState<SyncWatermark[] | null>(null);
  const [failed, setFailed] = useState(false);
  const reconnects = useReconnectCount();

  const load = useCallback(
    () =>
      adminApi
        .get<{ runs: AutomationJobRun[]; watermarks: SyncWatermark[] }>('/api/automation/overview')
        .then((res) => {
          setRuns(res.runs ?? []);
          setWatermarks(res.watermarks ?? []);
          setFailed(false);
        })
        .catch((err) => {
          setFailed(true);
          onToast(err instanceof ApiError ? err.message : 'Failed to load the run history.', 'error');
        }),
    [onToast]
  );

  useEffect(() => {
    void load();
  }, [load, reconnects, refresh]);

  const loadRow = (cols: number) => (
    <LoadRow cols={cols} failed={failed} loading={watermarks === null} onRetry={() => { setFailed(false); void load(); }} />
  );

  return (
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
              {loadRow(6)}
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
              {loadRow(5)}
              {watermarks?.length === 0 && <tr><td colSpan={5} style={{ color: 'var(--muted)' }}>No watermarks recorded.</td></tr>}
              {watermarks?.map((w) => (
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
  );
};
