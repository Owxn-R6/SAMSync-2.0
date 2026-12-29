import React, { useEffect, useState } from 'react';
import { RefreshCw, Sparkles } from 'lucide-react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { SupportCase } from '../types';
import { formatDateTime } from '../utils/localDate';

const PRIORITY_BADGE = {
  High: 'badge-red',
  Medium: 'badge-amber',
  Low: 'badge-gray',
} as const;
const RISK_BADGE = {
  High: 'badge-red',
  Medium: 'badge-amber',
  Low: 'badge-green',
} as const;

/** Issue #141: the AI summary of a ServiceNow case. Advisory only; anyone who can see the case can ask for a new one. */
export const CaseAiSummaryPanel: React.FC<{ supportCase: SupportCase }> = ({ supportCase }) => {
  const { role } = useRole();
  const ai = supportCase.aiSummary;
  const [queued, setQueued] = useState(false);
  const [error, setError] = useState('');
  const [paused, setPaused] = useState<string | null>(null);
  const s = ai?.summary;

  // Issue #703: over the daily AI limit nothing queued is made until tomorrow
  useEffect(() => {
    apiJson<{ message: string | null }>('/cases/summary/paused', role)
      .then((r) => setPaused(r.message ?? null))
      .catch(() => {});
  }, [role, supportCase.id]);

  const refresh = async () => {
    setError('');
    try {
      await apiJson(`/cases/${encodeURIComponent(supportCase.id)}/summary/refresh`, role, { method: 'POST' });
      setQueued(true);
    } catch (e) {
      setError((e as Error).message);
    }
  };

  const isQueued = queued || ai?.queued;
  return (
    <div className="card" style={{ marginTop: 16 }} aria-labelledby="ai-summary-title">
      <div className="card-header">
        <h3 id="ai-summary-title" style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <Sparkles size={16} aria-hidden /> AI summary
        </h3>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          {ai?.stale && <span className="badge badge-amber">Out of date</span>}
          {ai?.status === 'Failed' && <span className="badge badge-red">Last attempt failed</span>}
          {paused ? <span className="badge badge-amber">Paused</span> : isQueued && <span className="badge badge-blue">Queued</span>}
          <button className="btn" onClick={() => void refresh()} disabled={isQueued || !!paused} title={paused ?? undefined}>
            <RefreshCw size={14} /> {s ? 'Refresh' : 'Summarise'}
          </button>
        </div>
      </div>
      <div className="card-body">
        {error && (
          <p role="alert" style={{ color: 'var(--red-fg)' }}>
            {error}
          </p>
        )}
        {ai?.status === 'Failed' && ai.error && <p style={{ color: 'var(--red-fg)' }}>{ai.error}</p>}
        {paused && (
          <p role="status">
            {paused}. {isQueued ? 'The summary asked for will be made after that.' : 'No new summaries can be asked for until then.'}
          </p>
        )}
        {!s ? (
          <p style={{ color: 'var(--muted)' }}>
            {isQueued && !paused ? 'A summary has been asked for. It usually appears within a few minutes.' : 'No summary yet.'}
          </p>
        ) : (
          <>
            <p style={{ color: 'var(--muted)', fontSize: 12.5, marginTop: 0 }}>
              AI-generated from the ServiceNow notes: check before acting.
              {ai?.generatedAt ? ` Made ${formatDateTime(ai.generatedAt)}.` : ''}
            </p>
            <div
              style={{
                display: 'flex',
                gap: 16,
                flexWrap: 'wrap',
                marginBottom: 12,
              }}
            >
              <span>
                <strong>Waiting on:</strong> {s.waiting_on}
              </span>
              {s.category && (
                <span>
                  <strong>Category:</strong> {s.category}
                </span>
              )}
              <span>
                <strong>Risk:</strong> <span className={`badge ${RISK_BADGE[s.risk.level]}`}>{s.risk.level}</span>{' '}
                {s.risk.reason}
              </span>
            </div>
            <h4>Suggested next actions</h4>
            {s.next_actions.length ? (
              <ul>
                {s.next_actions.map((a, i) => (
                  <li key={i}>
                    <span className={`badge ${PRIORITY_BADGE[a.priority]}`}>{a.priority}</span> {a.action}
                  </li>
                ))}
              </ul>
            ) : (
              <p>None suggested.</p>
            )}
            <h4>What has been done</h4>
            <ul>
              {s.what_has_been_done.map((t, i) => (
                <li key={i}>{t}</li>
              ))}
            </ul>
            {s.key_facts.length > 0 && (
              <>
                <h4>Key facts</h4>
                <ul>
                  {s.key_facts.map((t, i) => (
                    <li key={i}>{t}</li>
                  ))}
                </ul>
              </>
            )}
          </>
        )}
      </div>
    </div>
  );
};
