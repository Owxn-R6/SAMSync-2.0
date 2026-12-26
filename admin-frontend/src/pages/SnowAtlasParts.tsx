import React, { useEffect } from 'react';
import { ConnectorTestPreview } from '../types';
import { SnowAtlasStep, TEST_STEPS, testVerdict, VERDICT_TEXT } from './snowAtlas';

// ORBIT's step-by-step Snow Atlas connection test, shown on the Connections page for SnowAtlas connections.

export type TestOutcome = { steps: SnowAtlasStep[]; succeeded: boolean; message: string } | 'waiting' | null;

const stepMark: Record<string, string> = { ok: '✓', bad: '✕', skip: '–' };

export const StepList: React.FC<{
  outcome: TestOutcome;
  waitingSteps?: readonly string[];
  verdictText?: Partial<Record<'ok' | 'part' | 'bad', string>>;
}> = ({ outcome, waitingSteps = TEST_STEPS, verdictText }) => {
  if (!outcome) return null;
  const steps: SnowAtlasStep[] =
    outcome === 'waiting'
      ? waitingSteps.map((name) => ({ name, permission: null, required: false, state: 'wait', text: 'Checking…' }))
      : outcome.steps;
  const verdict = outcome === 'waiting' ? null : testVerdict(outcome.steps, outcome.succeeded);
  const verdictMessage = verdict ? (verdictText?.[verdict] ?? VERDICT_TEXT[verdict]) : '';
  return (
    <div className="atlas-steps" aria-live="polite">
      {steps.map((s) => (
        <div key={s.name} className={`atlas-step atlas-step-${s.state}`}>
          <span className="atlas-step-mark">{stepMark[s.state] ?? '…'}</span>
          <strong>{s.name}</strong>
          <small>
            {s.text}
            {s.state === 'bad' && s.permission ? (
              <>
                {' '}
                <code>{s.permission}</code>
              </>
            ) : null}
          </small>
        </div>
      ))}
      {verdict && (
        <p className={`atlas-verdict atlas-verdict-${verdict}`}>
          {outcome !== 'waiting' && outcome.steps.length ? verdictMessage : outcome !== 'waiting' ? outcome.message : ''}
        </p>
      )}
    </div>
  );
};

// What the test read, shown in an overlay so you can check the connection pulls the right data.
export const ReadPreview: React.FC<{ preview: ConnectorTestPreview }> = ({ preview }) => (
  <div className="read-preview">
    {preview.figures.length > 0 && (
      <dl className="read-preview-figures">
        {preview.figures.map((f) => (
          <div key={f.label}>
            <dt>{f.label}</dt>
            <dd>{f.value}</dd>
          </div>
        ))}
      </dl>
    )}
    {preview.problems.length > 0 && (
      <div className="banner banner-error" role="alert">
        <strong>Some parts couldn't be read:</strong>
        <ul>
          {preview.problems.map((p) => (
            <li key={p}>{p}</li>
          ))}
        </ul>
      </div>
    )}
    {preview.tables.map((t) => (
      <section key={t.title} className="read-preview-table">
        <h3>{t.title}</h3>
        {t.rows.length === 0 ? (
          <p className="atlas-hint">None found.</p>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  {t.columns.map((c) => (
                    <th key={c}>{c}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {t.rows.map((r, i) => (
                  <tr key={i}>
                    {r.map((v, j) => (
                      <td key={j}>{v}</td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    ))}
  </div>
);

export const ReadPreviewOverlay: React.FC<{ title: string; preview: ConnectorTestPreview; onClose: () => void }> = ({ title, preview, onClose }) => {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);
  return (
    <div className="modal-backdrop read-preview-backdrop" data-dismiss onClick={onClose}>
      <div className="modal modal-wide" role="dialog" aria-modal="true" aria-label={`What ${title} read`} onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h2>What the test read: {title}</h2>
          <button type="button" className="btn btn-sm" onClick={onClose}>
            Close
          </button>
        </div>
        <p className="atlas-hint">A sample of the data the test pulled just now, so you can check it looks right. Nothing here is saved.</p>
        <ReadPreview preview={preview} />
      </div>
    </div>
  );
};
