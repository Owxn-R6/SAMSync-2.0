import React from 'react';
import { SnowAtlasStep, TEST_STEPS, testVerdict, VERDICT_TEXT } from './snowAtlas';

// ORBIT's step-by-step Snow Atlas connection test, shown on the Connections page for SnowAtlas connections.

export type TestOutcome = { steps: SnowAtlasStep[]; succeeded: boolean; message: string } | 'waiting' | null;

const stepMark: Record<string, string> = { ok: '✓', bad: '✕', skip: '–' };

export const StepList: React.FC<{ outcome: TestOutcome }> = ({ outcome }) => {
  if (!outcome) return null;
  const steps: SnowAtlasStep[] =
    outcome === 'waiting' ? TEST_STEPS.map((name) => ({ name, permission: null, required: false, state: 'wait', text: 'Checking…' })) : outcome.steps;
  const verdict = outcome === 'waiting' ? null : testVerdict(outcome.steps, outcome.succeeded);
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
        <p className={`atlas-verdict atlas-verdict-${verdict}`}>{outcome !== 'waiting' && outcome.steps.length ? VERDICT_TEXT[verdict] : outcome !== 'waiting' ? outcome.message : ''}</p>
      )}
    </div>
  );
};
