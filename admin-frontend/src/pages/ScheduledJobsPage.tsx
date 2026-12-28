import React, { useCallback, useEffect, useState } from 'react';
import { Play, RefreshCw } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { TabPanel, Tabs } from '../components/Tabs';
import { useTabParam } from '../hooks/useTabParam';
import { confirmDialog } from '../utils/confirmDialog';
import { RunHistory } from './RunHistory';

// Issue #565: every job that runs on a timer, and Run now. The API decides who may (Admins only) and refuses a second run while one is going
export interface ScheduledJob {
  key: string;
  name: string;
  owner: string;
  schedule: string;
  description: string;
  lastRunAt: string | null;
  lastResult: string | null;
  lastMessage: string | null;
  nextRunAt: string | null;
  running: boolean;
  cannotRun: string | null;
}

interface ScheduledJobsPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

const when = (at: string | null) => (at ? new Date(at).toLocaleString() : '—');

const resultPill = (result: string | null) =>
  result === 'Succeeded' ? 'pill-green' : result === 'Failed' ? 'pill-red' : 'pill-info';

export const ScheduledJobsPage: React.FC<ScheduledJobsPageProps> = ({ onToast }) => {
  const [tab, setTab] = useTabParam(['jobs', 'history']);
  const [refreshes, setRefreshes] = useState(0);
  const [jobs, setJobs] = useState<ScheduledJob[] | null>(null);
  const [starting, setStarting] = useState<string | null>(null);
  const reconnects = useReconnectCount();

  const load = useCallback(
    () =>
      adminApi
        .get<ScheduledJob[]>('/api/scheduled-jobs')
        .then(setJobs)
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load the scheduled jobs.', 'error')),
    [onToast]
  );

  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const runNow = async (job: ScheduledJob) => {
    if (!(await confirmDialog({ title: `Run "${job.name}" now?`, message: `It does exactly what its ${job.schedule.toLowerCase()} run does.`, confirmLabel: 'Run now' }))) return;
    setStarting(job.key);
    try {
      const res = await adminApi.post<{ message?: string }>(`/api/scheduled-jobs/${encodeURIComponent(job.key)}/run`);
      onToast(res.message ?? 'Started.');
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'It could not be started.', 'error');
    } finally {
      setStarting(null);
      void load();
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Scheduled jobs</h1>
          <p>Everything that runs on a timer. Run now starts a job straight away, the same way its schedule does, and is recorded in the audit log.</p>
        </div>
        <button type="button" className="btn" onClick={() => { void load(); setRefreshes((n) => n + 1); }}>
          <RefreshCw size={14} />
          <span>Refresh</span>
        </button>
      </div>

      <Tabs
        label="Scheduled jobs"
        active={tab}
        onChange={setTab}
        tabs={[
          { id: 'jobs', label: 'Jobs' },
          { id: 'history', label: 'Run history' },
        ]}
      />

      <TabPanel tab={tab}>
      {tab === 'history' && <RunHistory onToast={onToast} refresh={refreshes} />}
      {tab === 'jobs' && (
        <div className="card">
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Job</th>
                  <th>Schedule</th>
                  <th>Last run</th>
                  <th>Result</th>
                  <th>Next run</th>
                  <th>Run now</th>
                </tr>
              </thead>
              <tbody>
                {jobs?.length === 0 && (
                  <tr><td colSpan={6} style={{ color: 'var(--muted)' }}>No scheduled jobs.</td></tr>
                )}
                {jobs?.map((job) => (
                  <tr key={job.key}>
                    <td>
                      <div>{job.name} <span className="pill pill-info">{job.owner}</span></div>
                      <div style={{ fontSize: 12, color: 'var(--muted)' }}>{job.description}</div>
                    </td>
                    <td>{job.schedule}</td>
                    <td className="mono">{when(job.lastRunAt)}</td>
                    <td>
                      {job.running ? <span className="pill pill-info">Running</span> : job.lastResult && <span className={`pill ${resultPill(job.lastResult)}`}>{job.lastResult}</span>}
                      {job.lastMessage && <div style={{ fontSize: 12, color: 'var(--muted)' }}>{job.lastMessage}</div>}
                    </td>
                    <td className="mono">{when(job.nextRunAt)}</td>
                    <td>
                      <button
                        type="button"
                        className="btn btn-sm"
                        disabled={job.running || !!job.cannotRun || starting !== null}
                        title={job.cannotRun ?? (job.running ? 'It is running now.' : undefined)}
                        // The name starts with the words on the button, so voice control users can say them (WCAG 2.5.3)
                        aria-label={`${starting === job.key ? 'Starting…' : 'Run now'}: ${job.name}`}
                        onClick={() => void runNow(job)}
                      >
                        <Play size={14} />
                        <span>{starting === job.key ? 'Starting…' : 'Run now'}</span>
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      </TabPanel>
    </div>
  );
};
