import React from 'react';
import { Server } from 'lucide-react';
import { SnowAtlasSummary } from '../types';
import { atlasTime, extenderHealth } from './snowAtlas';

// The customer's latest Snow Atlas reading, as the automation engine stored it (GET /api/accounts/{id}/snow-atlas).
// Figures only: nothing is scored or banded here. ORBIT works out the scores. Each Extender's colour is the state the
// connector saved with the reading (TechHealth.ExtenderState), never worked out again on this page.

const n = (v: number | null) => (v === null ? '–' : v.toLocaleString('en-GB'));

const Figure: React.FC<{ label: string; value: React.ReactNode; note?: React.ReactNode }> = ({ label, value, note }) => (
  <div className="atlas-figure">
    <span className="atlas-label">{label}</span>
    <strong className="atlas-value">{value}</strong>
    {note ? <span className="atlas-note">{note}</span> : null}
  </div>
);

export const SnowAtlasCard: React.FC<{ data: SnowAtlasSummary | null }> = ({ data }) => {
  let body: React.ReactNode;
  if (data === null) {
    body = <p className="orbit-empty">Reading Snow Atlas figures…</p>;
  } else if (data.status === 'unavailable') {
    body = <p className="orbit-empty">Snow Atlas figures can't be read here right now.</p>;
  } else if (data.status === 'no-connection') {
    body = (
      <p className="orbit-empty">
        This customer has no Snow Atlas connection. An admin can add one in the Admin console's Connections tab.
      </p>
    );
  } else if (data.status === 'no-reading' || !data.reading) {
    body = (
      <p className="orbit-empty">
        {data.connection?.name ?? 'The Snow Atlas connection'} hasn't been read yet. Figures appear after its first daily
        read.
      </p>
    );
  } else {
    const r = data.reading;
    body = (
      <>
        <div className="atlas-figures">
          <Figure label="Active devices" value={n(r.total)} />
          <Figure
            label={`Reporting${r.reportingDays ? ` (last ${r.reportingDays} days)` : ''}`}
            value={n(r.reporting)}
            note={
              r.reportingPct !== null
                ? `${r.reportingPct}% of active devices${r.targetPct !== null ? ` (target ${r.targetPct}%)` : ''}`
                : null
            }
          />
          <Figure label="Not seen for 90+ days" value={n(r.old90)} />
          <Figure label="Newest scan" value={atlasTime(r.newestScan) ?? '–'} />
        </div>

        <div className="atlas-lists">
          <div data-testid="atlas-extenders">
            <h4>Extenders ({r.extenders.length})</h4>
            {r.extenders.length === 0 ? (
              <p className="orbit-empty">None reported.</p>
            ) : (
              <ul>
                {r.extenders.map((x, i) => {
                  const h = extenderHealth(x.state);
                  return (
                    <li key={`${x.name}-${i}`}>
                      <span className={`badge ${h.badge}`}>
                        <strong>{x.name}</strong>: {h.label}
                      </span>{' '}
                      {x.disabled ? 'Disabled' : (x.status ?? 'Status unknown')}
                    {x.release ? `, release ${x.release}` : ''}
                      {atlasTime(x.lastHeartbeat) ? `, last heartbeat ${atlasTime(x.lastHeartbeat)}` : ''}
                    </li>
                  );
                })}
              </ul>
            )}
            {r.latestExtender && <div className="atlas-note">Latest Extender release: {r.latestExtender}</div>}
          </div>
          <div data-testid="atlas-connectors">
            <h4>Connectors ({r.connectors.length})</h4>
            {r.connectors.length === 0 ? (
              <p className="orbit-empty">None reported.</p>
            ) : (
              <ul>
                {r.connectors.map((c, i) => (
                  <li key={`${c.name}-${i}`}>
                    <strong>{c.name}</strong> {c.sync ?? 'Sync unknown'}
                    {c.settings ? `, settings ${c.settings}` : ''}
                    {atlasTime(c.lastSync) ? `, last sync ${atlasTime(c.lastSync)}` : ''}
                    {c.message ? <div className="atlas-note">{c.message}</div> : null}
                  </li>
                ))}
              </ul>
            )}
          </div>
          <div data-testid="atlas-agents">
            <h4>Agent versions</h4>
            {r.agents.length === 0 ? (
              <p className="orbit-empty">{r.agentsNote ?? "Snow Atlas didn't return agent versions."}</p>
            ) : (
              <ul>
                {r.agents.map((a) => (
                  <li key={a.version}>
                    {a.version}: {n(a.devices)} devices
                  </li>
                ))}
              </ul>
            )}
            {r.agents.length > 0 && r.agentsNote && <div className="atlas-note">{r.agentsNote}</div>}
          </div>
        </div>

        {r.problems.length > 0 && (
          <p className="atlas-problems">Parts of the last read failed: {r.problems.join(', ')}.</p>
        )}
        <div className="orbit-date">
          Read from {data.connection?.name ?? 'Snow Atlas'} on {atlasTime(r.checkedAt) ?? 'an unknown date'} (UTC)
        </div>
      </>
    );
  }

  return (
    <div className="card orbit-card atlas-card">
      <div className="card-header">
        <h3>
          <Server size={15} /> Snow Atlas
        </h3>
      </div>
      <div className="card-body">{body}</div>
    </div>
  );
};
