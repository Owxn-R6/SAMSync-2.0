import React, { useCallback, useEffect, useState } from 'react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { Combobox } from './Combobox';
import { AdminConsoleLink } from '../pages/account/AdminConsoleLink';
import { formatDate } from '../utils/localDate';

// Issue #551: GET /api/playbooks/{accountId}
interface PlaybookRun {
  id: string;
  playbookId: string;
  name: string;
  startedAt: string;
  startedBy?: string | null;
  closedAt?: string | null;
  done: number;
  total: number;
  tasks: { id: string; name: string; done: boolean; dueDate?: string | null; overdue: boolean; assignedTo?: string | null }[];
}

export interface AccountPlaybooks {
  playbooks: { id: string; name: string; taskCount: number }[];
  runs: PlaybookRun[];
}

/**
 * Issue #551: start one of the Admins' playbooks on the account and tick off its tasks. A playbook can't start again here
 * while its tasks are still to do; the API refuses it, so the list only hides what is plainly open.
 */
export const AccountPlaybooksCard: React.FC<{ accountId: string }> = ({ accountId }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const canWrite = can('accounts:write');
  const [data, setData] = useState<AccountPlaybooks | null>(null);
  const [pick, setPick] = useState('');
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const load = useCallback(
    () =>
      apiJson<AccountPlaybooks>(`/playbooks/${encodeURIComponent(accountId)}`, role)
        .then(setData)
        .catch(() => setError("Couldn't load the playbooks.")),
    [accountId, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const send = async (path: string, method: 'POST' | 'PUT', body: object, done?: string) => {
    if (saving) return;
    setSaving(true);
    setError('');
    try {
      setData(await apiJson<AccountPlaybooks>(`/playbooks/${encodeURIComponent(accountId)}/${path}`, role, { method, body }));
      if (done) showToast(done);
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : 'That didn\u2019t save.');
      return false;
    } finally {
      setSaving(false);
    }
  };

  const start = async () => {
    const name = data?.playbooks.find((p) => p.id === pick)?.name;
    if (await send('start', 'POST', { playbookId: pick }, `Started "${name}"`)) setPick('');
  };

  const running = new Set(data?.runs.filter((r) => !r.closedAt && r.done < r.total).map((r) => r.playbookId));
  const startable = data?.playbooks.filter((p) => !running.has(p.id)) ?? [];

  return (
    <div className="card">
      <div className="card-header">
        <h3>Playbooks</h3>
      </div>
      <div className="card-body">
        {error && (
          <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
            {error}
          </div>
        )}
        {canWrite && data && data.playbooks.length > 0 && (
          <div style={{ display: 'flex', gap: 8, alignItems: 'flex-end', marginBottom: 12 }}>
            <div className="form-group" style={{ flex: 1, margin: 0 }}>
              <label htmlFor="playbook-pick">Start a playbook</label>
              <Combobox id="playbook-pick" className="select" value={pick} onChange={(e) => setPick(e.target.value)}>
                <option value="">{startable.length ? 'Pick a playbook...' : 'Every playbook is already running'}</option>
                {startable.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name} ({p.taskCount} tasks)
                  </option>
                ))}
              </Combobox>
            </div>
            <button type="button" className="btn btn-primary" disabled={!pick || saving} onClick={() => void start()}>
              Start
            </button>
          </div>
        )}
        {data?.playbooks.length === 0 && data.runs.length === 0 && (
          <span style={{ color: 'var(--muted)' }}>No playbooks yet. An Admin adds them under Lists &amp; templates in the admin console.{' '}
            <AdminConsoleLink path="/lists">Open Lists &amp; templates</AdminConsoleLink>
          </span>
        )}
        <div style={{ display: 'grid', gap: 10 }}>
          {data?.runs.map((r) => (
            <div key={r.id} style={{ background: 'var(--surface-alt)', border: '1px solid var(--border)', borderRadius: 8, padding: '10px 12px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
                <strong>{r.name}</strong>
                <span className={`badge ${r.done === r.total ? 'badge-green' : 'badge-blue'}`}>
                  {r.done === r.total ? 'Complete' : `${r.done} of ${r.total} done`}
                </span>
              </div>
              <progress value={r.done} max={Math.max(r.total, 1)} aria-label={`${r.name} progress`} style={{ width: '100%' }} />
              <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                Started {formatDate(r.startedAt)}
                {r.startedBy ? ` by ${r.startedBy}` : ''}
              </div>
              <ul style={{ listStyle: 'none', padding: 0, margin: '6px 0 0', display: 'grid', gap: 4 }}>
                {r.tasks.map((t) => (
                  <li key={t.id} style={{ fontSize: 13.5 }}>
                    <label style={{ display: 'inline-flex', gap: 6, alignItems: 'center' }}>
                      <input
                        type="checkbox"
                        checked={t.done}
                        disabled={!canWrite || saving}
                        onChange={(e) => void send(`tasks/${t.id}`, 'PUT', { done: e.target.checked })}
                      />
                      <span style={t.done ? { textDecoration: 'line-through' } : undefined}>{t.name}</span>
                    </label>
                    <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>
                      {' '}
                      &bull; {t.assignedTo ?? 'Nobody'}
                      {t.dueDate && <> &bull; due {formatDate(t.dueDate)}</>}
                    </span>
                    {t.overdue && (
                      <span className="badge badge-red" style={{ marginLeft: 6 }}>
                        Overdue
                      </span>
                    )}
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
};
