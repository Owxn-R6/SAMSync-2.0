import React from 'react';
import { AccountHealth } from '../types';
import { HEALTH_BADGE, firedSignals, healthSource, healthSummary } from './accountHealth';

/** The account header's health badge: ORBIT's score, with SAMSync's warning signs behind it. Hover lists them; clicking opens the same list. */
export const AccountHealthBadge: React.FC<{ health: AccountHealth | undefined }> = ({ health }) => {
  if (!health) return null;
  const fired = firedSignals(health);
  const scored = health.rag !== null && health.score !== null;
  return (
    <details className="health-badge" title={healthSummary(health)}>
      <summary
        className={`badge ${health.rag ? HEALTH_BADGE[health.rag] : 'badge-gray'}`}
        // Starts with the words on the badge, so voice control users can say them (WCAG 2.5.3)
        aria-label={scored ? `Health ${health.rag} ${health.score} of 100 from ORBIT. Show warning signs` : 'Health not scored yet by ORBIT. Show warning signs'}
      >
        {scored ? `Health ${health.rag} · ${health.score}` : 'Health not scored yet'}
      </summary>
      <div className="health-badge-panel card">
        <p style={{ margin: '0 0 6px', color: 'var(--muted)' }}>{healthSource(health)}</p>
        {fired.length === 0 ? (
          <p style={{ margin: 0 }}>No warning signs.</p>
        ) : (
          <ul>
            {fired.map((s) => (
              <li key={s.key}>
                <strong>{s.label}</strong>: {s.value}
              </li>
            ))}
          </ul>
        )}
      </div>
    </details>
  );
};
