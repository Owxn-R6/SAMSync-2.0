import React from 'react';
import { HealthSummary, SnowAtlasCustomer, SnowAtlasStep, TEST_STEPS, testVerdict, trendText, bandPill, VERDICT_TEXT } from './snowAtlas';

// Pieces of ORBIT's Snow Atlas screen, used by the Connections page for SnowAtlas connections.

export type TestOutcome = { steps: SnowAtlasStep[]; succeeded: boolean; message: string } | 'waiting' | null;

export function when(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleString();
}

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

export const HealthDetail: React.FC<{ summary: HealthSummary }> = ({ summary }) => (
  <div className="atlas-health">
    <div className="atlas-parts">
      {(summary.parts ?? []).map((p) => (
        <div key={p.key} className="atlas-part">
          <div className="atlas-part-head">
            <strong>{p.name}</strong>
            <span className="tabular">{p.got === null ? 'not counted' : `${p.got} / ${p.max}`}</span>
          </div>
          <div className="atlas-bar" aria-hidden="true">
            <span style={{ width: `${p.got === null ? 0 : Math.max(0, Math.min(100, (100 * p.got) / p.max))}%` }} />
          </div>
          <small>{p.note}</small>
        </div>
      ))}
    </div>

    {(summary.fixes ?? []).length > 0 && (
      <div className="atlas-fixes">
        <h4>What to fix</h4>
        {(summary.fixes ?? []).map((f) => (
          <div key={f.key} className="atlas-fix">
            <span className={`pill ${f.level === 'red' ? 'pill-red' : f.level === 'amber' ? 'pill-amber' : 'pill-muted'}`}>{f.points > 0 ? `+${f.points}` : 'note'}</span>
            <span>{f.text}</span>
          </div>
        ))}
      </div>
    )}

    <div className="atlas-lists">
      {(summary.extenders ?? []).length > 0 && (
        <div>
          <h4>Extenders{summary.latestExtender ? ` (newest release ${summary.latestExtender})` : ''}</h4>
          {(summary.extenders ?? []).map((x) => (
            <div key={x.name} className="atlas-row">
              <strong>{x.name}</strong>
              <small>
                {x.disabled ? 'switched off' : x.status || 'not reporting'}
                {x.release ? ` · ${x.release}` : ''}
                {x.lastHeartbeat ? ` · heartbeat ${when(x.lastHeartbeat)}` : ''}
              </small>
            </div>
          ))}
        </div>
      )}
      {(summary.connectors ?? []).length > 0 && (
        <div>
          <h4>Connectors</h4>
          {(summary.connectors ?? []).map((x) => (
            <div key={`${x.kind}-${x.name}`} className="atlas-row">
              <strong>{x.name}</strong>
              <small>
                {x.kind} · {x.settings ? `${x.settings}, ` : ''}
                {x.sync}
                {x.lastSync ? ` · last sync ${when(x.lastSync)}` : ''}
              </small>
            </div>
          ))}
        </div>
      )}
      {(summary.agentVersions ?? []).length > 0 && (
        <div>
          <h4>Agent versions</h4>
          {(summary.agentVersions ?? []).map((a) => (
            <div key={a.version} className="atlas-row">
              <strong>{a.version}</strong>
              <small>
                {a.devices.toLocaleString()} devices ({a.pct}%){a.current ? ` · ${a.current}` : ''} · {a.supportLabel}
              </small>
            </div>
          ))}
        </div>
      )}
    </div>
  </div>
);


// The health reading under a SnowAtlas connection: last test steps, the score's parts, fixes, lists and history
export const SnowAtlasHealthPanel: React.FC<{ customer: SnowAtlasCustomer | undefined; outcome: TestOutcome }> = ({ customer: c, outcome }) => {
  const s = c?.health?.summary;
  const scored = (c?.history ?? []).filter((h) => h.score !== null);
  return (
    <div>
      {outcome ? <StepList outcome={outcome} /> : null}
      {c?.dataset?.lastPollStatus && c.dataset.lastPollStatus !== 'Succeeded' && c.dataset.lastError ? (
        <div className="banner banner-warn">Last read: {c.dataset.lastError}</div>
      ) : null}
      {s ? (
        <>
          <p className="atlas-summary">
            {typeof s.score === 'number' ? (
              <>
                <span className={`pill ${bandPill(s.band)}`}>
                  <span className="tabular">{s.score}</span>
                </span>{' '}
                {trendText(s.trend)} ·{' '}
              </>
            ) : null}
            {typeof s.reportingPct === 'number'
              ? `${Math.floor(s.reportingPct)}% of ${(s.devices ?? 0).toLocaleString()} active devices reported in the last ${s.days ?? c?.reportingDays} days (target ${s.target ?? c?.targetPct}%).`
              : 'No device counts yet.'}
            {s.old90 ? ` ${s.old90.toLocaleString()} devices haven't been seen for 90+ days.` : ''}
            {s.capped ? ' Held under green until the target is met.' : ''}
          </p>
          <HealthDetail summary={s} />
        </>
      ) : (
        <p className="atlas-summary">Not read yet. Choose Read now.</p>
      )}
      {scored.length > 1 && (
        <div className="atlas-history" aria-label="Daily score, last 90 days">
          {scored.map((h) => (
            <span key={h.date} title={`${h.date}: ${h.score}`} style={{ height: `${Math.max(4, h.score as number)}%` }} />
          ))}
        </div>
      )}
    </div>
  );
};
