import React from 'react';
import { AccountHealth } from '../types';
import { HEALTH_BADGE, firedSignals, healthSummary } from './accountHealth';

/** The account header's health badge. Hover lists the fired signals; clicking opens the same list. */
export const AccountHealthBadge: React.FC<{ health: AccountHealth | undefined }> = ({ health }) => {
  if (!health) return null;
  const fired = firedSignals(health);
  return (
    <details className="health-badge" title={healthSummary(health)}>
      <summary className={`badge ${HEALTH_BADGE[health.rag]}`} aria-label={`Health ${health.rag}, score ${health.score} of 100. Show signals`}>
        Health {health.rag} · {health.score}
      </summary>
      <div className="health-badge-panel card">
        {fired.length === 0 ? (
          <p style={{ margin: 0 }}>No warning signals.</p>
        ) : (
          <ul>
            {fired.map((s) => (
              <li key={s.key}>
                <strong>{s.label}</strong>: {s.value} <span className="mono-id">-{s.points}</span>
              </li>
            ))}
          </ul>
        )}
      </div>
    </details>
  );
};
