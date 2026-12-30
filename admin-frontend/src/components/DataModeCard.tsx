import { HelpTip } from './HelpTip';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { DATA_MODE_CHANGED, dataModeChanged } from '../hooks/useDataMode';

export interface DataModeState {
  mode: 'live' | 'demo' | 'unset';
  available: boolean;
  demoConfigured: boolean;
  passwordSet: boolean;
  updatedAt?: string | null;
  updatedBy?: string | null;
}

const errorStyle = { color: 'var(--danger, #b91c1c)', margin: 0 };

/** One password box with its label. Never autofilled. */
const Password: React.FC<{ label: string; value: string; onChange: (v: string) => void; inputRef?: React.Ref<HTMLInputElement>; invalid?: boolean }> = (
  { label, value, onChange, inputRef, invalid }
) => (
  <label style={{ display: 'grid', gap: 4 }}>
    {label}
    <input
      type="password"
      autoComplete="off"
      ref={inputRef}
      value={value}
      required
      aria-invalid={invalid || undefined}
      aria-describedby={invalid ? 'data-mode-error' : undefined}
      onChange={(e) => onChange(e.target.value)}
    />
  </label>
);

/** Issues #140 and #784: Sync and ORBIT show demo data until an Admin unlocks live with the unlock password. */
export const DataModeCard: React.FC = () => {
  const [state, setState] = useState<DataModeState | null>(null);
  const [form, setForm] = useState<'unlock' | 'password' | null>(null);
  const [password, setPassword] = useState('');
  const [next, setNext] = useState('');
  const [again, setAgain] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const box = useRef<HTMLInputElement>(null);

  const load = useCallback(
    () =>
      adminApi
        .get<DataModeState>('/api/data-mode')
        .then(setState)
        .catch((e: Error) => setError(e.message)),
    []
  );

  useEffect(() => {
    void load();
    const again = () => void load();
    window.addEventListener(DATA_MODE_CHANGED, again);
    return () => window.removeEventListener(DATA_MODE_CHANGED, again);
  }, [load]);

  const open = (which: 'unlock' | 'password' | null) => {
    setForm(which);
    setPassword('');
    setNext('');
    setAgain('');
    setError('');
    setMessage('');
  };

  useEffect(() => {
    if (form) box.current?.focus();
  }, [form]);

  const run = async (call: () => Promise<{ warning?: string | null } | undefined>, done: string) => {
    setSaving(true);
    setError('');
    setMessage('');
    try {
      const result = await call();
      open(null);
      setMessage(result?.warning ? `${done} ${result.warning}` : done);
      await load();
      dataModeChanged();
    } catch (e) {
      setError((e as Error).message);
      setPassword('');
      box.current?.focus();
    } finally {
      setSaving(false);
    }
  };

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (form === 'unlock') {
      void run(() => adminApi.put('/api/data-mode', { mode: 'live', password }), 'Live data is unlocked.');
    } else if (next !== again) {
      setMessage('');
      setError("The two new passwords don't match.");
    } else {
      void run(() => adminApi.put('/api/data-mode/password', { current: state?.passwordSet ? password : null, next }), 'Unlock password saved.');
    }
  };

  const mode = state?.mode;
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <div className="label-row"><h2 className="card-title">Data shown in Sync and ORBIT</h2><HelpTip field="dataMode" /></div>
        {state && (
          <span className={`pill ${mode === 'live' ? 'pill-amber' : mode === 'demo' ? 'pill-green' : 'pill-red'}`}>
            {mode === 'live' ? 'Unlocked (live)' : mode === 'demo' ? 'Locked (demo)' : 'Not set: Sync and ORBIT show nothing'}
          </span>
        )}
      </div>
      <p style={{ marginTop: 0 }}>
        Applies to every user. Sync and ORBIT show made-up customers unless live data is unlocked with the unlock password.
        It stays unlocked until someone locks it.
      </p>
      {state && !state.available ? (
        <p>The switch needs the PostgreSQL database.</p>
      ) : (
        state && (
          <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
            {mode !== 'live' && (
              <button type="button" className="btn btn-primary" disabled={saving || !state.passwordSet} onClick={() => open('unlock')}>
                Unlock live data
              </button>
            )}
            {mode !== 'demo' && (
              <button
                type="button"
                className="btn btn-primary"
                disabled={saving}
                onClick={() => void run(() => adminApi.put('/api/data-mode', { mode: 'demo' }), 'Live data is locked.')}
              >
                Lock now
              </button>
            )}
            <button type="button" className="btn" disabled={saving} onClick={() => open('password')}>
              {state.passwordSet ? 'Change unlock password' : 'Set unlock password'}
            </button>
            {!state.passwordSet && <span>Set an unlock password first.</span>}
            {!state.demoConfigured && <span>No demo database is configured yet.</span>}
            {state.updatedAt && (
              <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>
                Last changed {new Date(state.updatedAt).toLocaleString()}
                {state.updatedBy ? ` by ${state.updatedBy}` : ''}
              </span>
            )}
          </div>
        )
      )}
      {form && (
        <form onSubmit={submit} style={{ display: 'grid', gap: 8, maxWidth: 360, marginTop: 12 }}>
          {form === 'unlock' ? (
            <Password label="Unlock password" value={password} onChange={setPassword} inputRef={box} invalid={!!error} />
          ) : (
            <>
              {state?.passwordSet && <Password label="Current unlock password" value={password} onChange={setPassword} inputRef={box} invalid={!!error} />}
              <Password label="New unlock password" value={next} onChange={setNext} inputRef={state?.passwordSet ? undefined : box} />
              <Password label="New unlock password again" value={again} onChange={setAgain} />
              <span className="field-hint">At least 12 characters, with a capital letter, a small letter, a number and a special character.</span>
            </>
          )}
          {error && <p id="data-mode-error" role="alert" style={errorStyle}>{error}</p>}
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="submit" className="btn btn-primary" disabled={saving}>
              {form === 'unlock' ? 'Unlock' : 'Save password'}
            </button>
            <button type="button" className="btn" onClick={() => open(null)}>
              Cancel
            </button>
          </div>
        </form>
      )}
      {!form && error && <p role="alert" style={errorStyle}>{error}</p>}
      <p role="status" style={{ marginBottom: 0 }}>{message}</p>
    </div>
  );
};
