import { HelpTip } from './HelpTip';
import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { confirmDialog } from '../utils/confirmDialog';

export interface DataModeState {
  mode: 'live' | 'demo' | 'unset';
  available: boolean;
  demoConfigured: boolean;
  updatedAt?: string | null;
  updatedBy?: string | null;
}

/** Issue #140: switches SAMSync and ORBIT between the live database and the separate demo database. */
export const DataModeCard: React.FC = () => {
  const [state, setState] = useState<DataModeState | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');

  const load = () =>
    adminApi
      .get<DataModeState>('/api/data-mode')
      .then(setState)
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const switchTo = async (mode: 'live' | 'demo') => {
    const ok = await confirmDialog({
      title: mode === 'demo' ? 'Switch Sync and ORBIT to DEMO data for everyone?' : 'Switch Sync and ORBIT back to LIVE data for everyone?',
      message: mode === 'demo' ? 'Users will see made-up customers until you switch back.' : undefined,
      confirmLabel: mode === 'demo' ? 'Show demo data' : 'Show live data',
      word: mode.toUpperCase(),
    });
    if (!ok) return;
    setSaving(true);
    setError('');
    try {
      await adminApi.put('/api/data-mode', { mode });
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const mode = state?.mode;
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <div className="label-row"><h2 className="card-title">Data shown in Sync and ORBIT</h2><HelpTip field="dataMode" /></div>
        {state && (
          <span className={`pill ${mode === 'live' ? 'pill-green' : mode === 'demo' ? 'pill-amber' : 'pill-red'}`}>
            {mode === 'live' ? 'Live data' : mode === 'demo' ? 'Demo data' : 'Not set: Sync and ORBIT show nothing'}
          </span>
        )}
      </div>
      <p style={{ marginTop: 0 }}>
        Applies to every user. Demo data comes from a separate database of made-up customers, so nothing done in demo
        reaches live records. This admin console always shows live data.
      </p>
      {state && !state.available ? (
        <p>The switch needs the PostgreSQL database.</p>
      ) : (
        <div role="group" aria-label="Data source" style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <button
            type="button"
            className={`btn ${mode === 'live' ? 'btn-primary' : ''}`}
            aria-pressed={mode === 'live'}
            disabled={!state || saving || mode === 'live'}
            onClick={() => void switchTo('live')}
          >
            Live data
          </button>
          <button
            type="button"
            className={`btn ${mode === 'demo' ? 'btn-primary' : ''}`}
            aria-pressed={mode === 'demo'}
            disabled={!state || saving || mode === 'demo' || !state.demoConfigured}
            onClick={() => void switchTo('demo')}
          >
            Demo data
          </button>
          {state && !state.demoConfigured && <span>No demo database is configured yet.</span>}
          {state?.updatedAt && (
            <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>
              Last changed {new Date(state.updatedAt).toLocaleString()}
              {state.updatedBy ? ` by ${state.updatedBy}` : ''}
            </span>
          )}
        </div>
      )}
      {error && (
        <p role="alert" style={{ color: 'var(--danger, #b91c1c)' }}>
          {error}
        </p>
      )}
    </div>
  );
};
