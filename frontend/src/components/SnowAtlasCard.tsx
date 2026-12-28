import React from 'react';
import { Server } from 'lucide-react';
import { LicencePublisherTrend, SnowAtlasSummary } from '../types';
import { orbitDate } from './orbitIndicators';
import { atlasTime, extenderHealth } from './snowAtlas';
import { AdminConsoleLink } from '../pages/account/AdminConsoleLink';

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

// Issue #548: owned and needed as two lines on one scale, so a gap opening up shows. The words beside it say the same.
const LicenceSpark: React.FC<{ t: LicencePublisherTrend }> = ({ t }) => {
  const pts = t.points;
  if (pts.length < 2) return null;
  const top = Math.max(1, ...pts.map((p) => Math.max(p.owned, p.required ?? 0)));
  const line = (v: (p: (typeof pts)[number]) => number | null) =>
    pts
      .map((p, i) => [i, v(p)] as const)
      .filter(([, y]) => y !== null)
      .map(([i, y]) => `${(1 + (118 * i) / (pts.length - 1)).toFixed(1)},${(27 - (26 * (y as number)) / top).toFixed(1)}`)
      .join(' ');
  return (
    <svg className="orbit-spark" aria-hidden="true" width="120" height="28" viewBox="0 0 120 28">
      <polyline fill="none" stroke="currentColor" strokeWidth="1.5" points={line((p) => p.owned)} />
      <polyline fill="none" stroke="var(--amber-fg)" strokeWidth="1.5" strokeDasharray="3 2" points={line((p) => p.required)} />
    </svg>
  );
};

/** "Shortfall up 12 since 1 Oct 2026" and the like, from the first and last day shown. */
function licenceChange(t: LicencePublisherTrend): string {
  const first = t.points[0];
  const last = t.points[t.points.length - 1];
  if (!first || !last || last.shortfall === null) return 'No compliance figures';
  if (t.points.length < 2 || first.shortfall === null) return 'No trend yet';
  const d = last.shortfall - first.shortfall;
  const since = orbitDate(first.date) ?? first.date;
  return d === 0 ? `No change since ${since}` : `Shortfall ${d > 0 ? 'up' : 'down'} ${n(Math.abs(d))} since ${since}`;
}

const LicencePositions: React.FC<{ trends: LicencePublisherTrend[] }> = ({ trends }) => (
  <div className="atlas-licences" data-testid="atlas-licences">
    <h4>Licence position</h4>
    <table className="data-table">
      <thead>
        <tr>
          <th scope="col">Publisher</th>
          <th scope="col">Owned</th>
          <th scope="col">Needed</th>
          <th scope="col">Shortfall</th>
          <th scope="col">Trend (owned solid, needed dashed)</th>
        </tr>
      </thead>
      <tbody>
        {trends.map((t) => {
          const last = t.points[t.points.length - 1];
          return (
            <tr key={t.publisher}>
              <th scope="row">{t.publisher}</th>
              <td>{n(last.owned)}</td>
              <td>{n(last.required)}</td>
              <td>{last.shortfall ? <span className="badge badge-amber">{n(last.shortfall)}</span> : n(last.shortfall)}</td>
              <td>
                <LicenceSpark t={t} /> <span className="atlas-note">{licenceChange(t)}</span>
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
    <div className="atlas-note">
      From the licences and compliance summary in each daily read. Needed is what Snow Atlas says the estate requires.
    </div>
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
        This customer has no Snow Atlas connection. An admin can add one in the Admin console's Connections tab.{' '}
        <AdminConsoleLink path="/connections">Open Connections</AdminConsoleLink>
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
      <div className="card-body">
        {body}
        {data && data.status !== 'unavailable' && (data.licencePositions?.length ?? 0) > 0 && (
          <LicencePositions trends={data.licencePositions!} />
        )}
      </div>
    </div>
  );
};
