import { HelpTip } from './HelpTip';
import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

type Mode = 'off' | 'manual' | 'automatic';

interface AiSummaryState {
  available: boolean;
  mode?: Mode;
  dailyLimit?: number;
  usedToday?: number;
  summaries?: number;
  spendLimitGbp?: number;
  spentTodayGbp?: number;
  problemMatching?: boolean;
}

const MODES: { value: Mode; label: string; help: string }[] = [
  { value: 'off', label: 'Off', help: 'No AI summaries are made.' },
  {
    value: 'manual',
    label: 'Manual',
    help: 'Only cases someone presses Summarise on.',
  },
  {
    value: 'automatic',
    label: 'Automatic',
    help: 'Every open case of a mapped customer, whenever its ServiceNow notes change.',
  },
];

/** Issue #141: pause or limit AI case summaries, so dev can try a few before summarising everything. */
export const AiSummariesCard: React.FC = () => {
  const [state, setState] = useState<AiSummaryState | null>(null);
  const [mode, setMode] = useState<Mode>('off');
  const [limit, setLimit] = useState(0);
  const [spend, setSpend] = useState('');
  const [matching, setMatching] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');

  const load = () =>
    adminApi
      .get<AiSummaryState>('/api/ai-summaries')
      .then((s) => {
        setState(s);
        setMode(s.mode ?? 'off');
        setLimit(s.dailyLimit ?? 0);
        setSpend(String(s.spendLimitGbp ?? ''));
        setMatching(s.problemMatching ?? false);
      })
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const save = async () => {
    setSaving(true);
    setError('');
    try {
      await adminApi.put('/api/ai-summaries', { mode, dailyLimit: limit, spendLimitGbp: Number(spend), problemMatching: matching });
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const changed =
    state?.available && (mode !== state.mode || limit !== state.dailyLimit || spend !== String(state.spendLimitGbp ?? '') || matching !== (state.problemMatching ?? false));
  const paused = state?.available && (state.spentTodayGbp ?? 0) >= (state.spendLimitGbp ?? Infinity);
  useUnsavedWarning(!!changed);
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">AI case summaries</h2>
        {state?.available && (
          <span
            className={`pill ${state.mode === 'off' ? 'pill-red' : state.mode === 'manual' ? 'pill-amber' : 'pill-green'}`}
          >
            {MODES.find((m) => m.value === state.mode)?.label ?? 'Off'}
          </span>
        )}
      </div>
      {state && !state.available ? (
        <p>AI summaries need the PostgreSQL database.</p>
      ) : (
        <>
          <fieldset style={{ border: 0, padding: 0, margin: '0 0 8px' }}>
            <legend style={{ fontWeight: 600, marginBottom: 4 }}>When to summarise</legend>
            {MODES.map((m) => (
              <label key={m.value} style={{ display: 'block', marginBottom: 4 }}>
                <input
                  type="radio"
                  name="ai-mode"
                  value={m.value}
                  checked={mode === m.value}
                  onChange={() => setMode(m.value)}
                  disabled={!state}
                />{' '}
                <strong>{m.label}</strong>: {m.help}
              </label>
            ))}
          </fieldset>
          <label
            style={{
              display: 'flex',
              gap: 8,
              alignItems: 'center',
              flexWrap: 'wrap',
            }}
          >
            Most AI calls a day
            <input
              type="number"
              min={0}
              max={1000}
              value={limit}
              onChange={(e) => setLimit(Math.max(0, Math.min(1000, Number(e.target.value) || 0)))}
              style={{ width: 90 }}
              disabled={!state}
            />
            {state?.available && (
              <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>
                {state.usedToday} used today · {state.summaries} cases summarised
              </span>
            )}
          </label>
          <div className="label-row" style={{ marginTop: 8 }}>
          <label style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginTop: 8 }}>
            Daily AI spend limit, all AI features (£)
            <input
              type="number"
              min={0}
              max={1000}
              step="0.01"
              value={spend}
              onChange={(e) => setSpend(e.target.value)}
              style={{ width: 90 }}
              disabled={!state}
            />
            {state?.available && (
              <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>
                About £{Number(state.spentTodayGbp ?? 0).toFixed(2)} of £{Number(state.spendLimitGbp ?? 0).toFixed(2)} used today
              </span>
            )}
          </label>
          <HelpTip field="aiSpend" />
          </div>
          <label style={{ display: 'block', marginTop: 8 }}>
            <input type="checkbox" checked={matching} onChange={(e) => setMatching(e.target.checked)} disabled={!state} />{' '}
            <strong>AI problem matching</strong>: match cases to problems by meaning. Sends case text, with names, email addresses and phone
            numbers removed, to Azure OpenAI. Leave off until the legal check is done.
          </label>
          {paused && <p role="status">AI paused until tomorrow (daily limit reached)</p>}
          <button
            type="button"
            className="btn btn-primary"
            style={{ marginTop: 8 }}
            disabled={!changed || spend === '' || saving}
            onClick={() => void save()}
          >
            Save
          </button>
        </>
      )}
      {error && (
        <p role="alert" style={{ color: 'var(--danger, #b91c1c)' }}>
          {error}
        </p>
      )}
    </div>
  );
};
