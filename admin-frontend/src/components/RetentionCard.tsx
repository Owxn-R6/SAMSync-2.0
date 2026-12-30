import { HelpTip } from './HelpTip';
import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { confirmDialog } from '../utils/confirmDialog';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

interface DataSet {
  key: string;
  label: string;
  action: string;
  defaultDays: number;
  enabled: boolean;
  days: number;
}

interface RetentionState {
  available: boolean;
  minDays?: number;
  maxDays?: number;
  dataSets?: DataSet[];
}

type Counts = Record<string, number>;

const years = (days: number) => (days >= 365 ? `about ${Math.round((days / 365) * 10) / 10} years` : `${days} days`);

/**
 * Issue #580: the data retention schedule. One switch and period per data set, all off to start with: legal hasn't confirmed
 * the periods and anonymising can't be undone. Preview counts what tonight's run (02:30 UK) would change, changing nothing.
 */
export const RetentionCard: React.FC = () => {
  const [state, setState] = useState<RetentionState | null>(null);
  const [rows, setRows] = useState<DataSet[]>([]);
  const [preview, setPreview] = useState<{ live: Counts; demo: Counts | null } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const show = (s: RetentionState) => {
    setState(s);
    setRows(s.dataSets ?? []);
  };

  useEffect(() => {
    adminApi
      .get<RetentionState>('/api/retention')
      .then(show)
      .catch((e: Error) => setError(e.message));
  }, []);

  const changed = JSON.stringify(rows) !== JSON.stringify(state?.dataSets ?? []);
  const set = (key: string, patch: Partial<DataSet>) => setRows((r) => r.map((d) => (d.key === key ? { ...d, ...patch } : d)));
  useUnsavedWarning(changed);

  const run = async (work: () => Promise<void>) => {
    setBusy(true);
    setError('');
    try {
      await work();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const save = () =>
    run(async () => {
      const turnedOn = rows.filter((d) => d.enabled && !state?.dataSets?.find((o) => o.key === d.key)?.enabled);
      const ok =
        turnedOn.length === 0 ||
        (await confirmDialog({
          title: `Switch on ${turnedOn.map((d) => d.label).join(', ')}?`,
          message: "From tonight's run, records older than the period are anonymised or deleted. This cannot be undone.",
          confirmLabel: 'Switch on',
          word: 'DELETE',
        }));
      if (!ok) return;
      show(await adminApi.put<RetentionState>('/api/retention', { rules: Object.fromEntries(rows.map((d) => [d.key, { enabled: d.enabled, days: d.days }])) }));
      setPreview(null);
    });

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <div className="label-row"><h2 className="card-title">Retention</h2><HelpTip field="retention" /></div>
        {state?.available && (
          <span className={`pill ${rows.some((d) => d.enabled) ? 'pill-amber' : 'pill-red'}`}>
            {rows.filter((d) => d.enabled).length} of {rows.length} on
          </span>
        )}
      </div>
      {state && !state.available ? (
        <p>Retention needs the PostgreSQL database.</p>
      ) : (
        <>
          <p style={{ marginTop: 0 }}>
            Every night at 02:30 (UK) the Data Retention job anonymises or deletes records older than each switched-on period, on the
            live and demo databases. Anonymising keeps the numbers (customer, dates, scores, hours, values) and removes what identifies a
            person. Customers under legal hold are left alone. Use Preview first: it changes nothing.
          </p>
          <div className="table-wrap" tabIndex={0} role="region" aria-label="Retention rules">
            <table className="table">
              <thead>
                <tr>
                  <th>On</th>
                  <th>Data</th>
                  <th>Period (days)</th>
                  <th>What happens</th>
                  {preview && <th>Would change now</th>}
                </tr>
              </thead>
              <tbody>
                {rows.map((d) => (
                  <tr key={d.key}>
                    <td>
                      <input type="checkbox" aria-label={`${d.label} on`} checked={d.enabled} disabled={busy} onChange={(e) => set(d.key, { enabled: e.target.checked })} />
                    </td>
                    <td>{d.label}</td>
                    <td>
                      <input
                        type="number"
                        aria-label={`${d.label} period in days`}
                        min={state?.minDays}
                        max={state?.maxDays}
                        value={d.days}
                        disabled={busy}
                        onChange={(e) => set(d.key, { days: Number(e.target.value) || 0 })}
                        style={{ width: 80 }}
                      />
                      <div style={{ color: 'var(--muted)', fontSize: 12 }}>{years(d.days)}</div>
                    </td>
                    <td style={{ fontSize: 12.5 }}>{d.action}</td>
                    {preview && (
                      <td>
                        {preview.live[d.key] ?? 0}
                        {preview.demo && <span style={{ color: 'var(--muted)' }}> (demo {preview.demo[d.key] ?? 0})</span>}
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
            <button type="button" className="btn btn-primary" disabled={!changed || busy} onClick={() => void save()}>
              Save
            </button>
            <button
              type="button"
              className="btn"
              disabled={busy || changed || !state}
              title={changed ? 'Save first: the preview uses the saved periods' : undefined}
              onClick={() => void run(async () => setPreview(await adminApi.post('/api/retention/preview')))}
            >
              Preview
            </button>
          </div>
        </>
      )}
      {error && (
        <p role="alert" style={{ color: 'var(--red-fg)' }}>
          {error}
        </p>
      )}
    </div>
  );
};
