import React from 'react';
import { Server } from 'lucide-react';
import { SnowSlmSummary } from '../types';
import { atlasTime } from './snowAtlas';
import { AdminConsoleLink } from '../pages/account/AdminConsoleLink';

const n = (v: number | null | undefined) => (v === null || v === undefined ? '–' : v.toLocaleString('en-GB'));

const Figure: React.FC<{ label: string; value: React.ReactNode; note?: React.ReactNode }> = ({ label, value, note }) => (
  <div className="atlas-figure">
    <span className="atlas-label">{label}</span>
    <strong className="atlas-value">{value}</strong>
    {note ? <span className="atlas-note">{note}</span> : null}
  </div>
);

/**
 * Displays the customer's latest Snow License Manager (SLM 9 / SPE) reading stored by the automation engine.
 * Figures only: nothing is scored or banded in Sync.
 */
export const SnowSlmCard: React.FC<{ data: SnowSlmSummary | null }> = ({ data }) => {
  let body: React.ReactNode;
  if (data === null) {
    body = <p className="orbit-empty">Reading Snow License Manager figures…</p>;
  } else if (data.status === 'unavailable') {
    body = <p className="orbit-empty">Snow License Manager figures can&apos;t be read here right now.</p>;
  } else if (data.status === 'no-connection') {
    body = (
      <p className="orbit-empty">
        This customer has no Snow License Manager connection. An admin can add one in the Admin console&apos;s Connections tab.{' '}
        <AdminConsoleLink path="/connections">Open Connections</AdminConsoleLink>
      </p>
    );
  } else if (data.status === 'no-reading' || !data.reading) {
    body = (
      <p className="orbit-empty">
        {data.connection?.name ?? 'The SLM connection'} hasn&apos;t been read yet. Figures appear after its first daily read.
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
          <Figure label="Not seen 90+ days" value={n(r.old90)} />
          <Figure label="Quarantined" value={n(r.quarantined)} />
          <Figure label="Newest scan" value={atlasTime(r.newestScan) ?? '–'} />
          <Figure label="Users" value={n(r.usersCount)} />
          <Figure label="Applications" value={n(r.applicationsCount)} />
          <Figure label="Licences" value={n(r.licencesCount)} />
        </div>

        {r.agents.length > 0 && (
          <div className="atlas-licences" style={{ marginTop: 16 }}>
            <h4>Agent versions</h4>
            <table className="data-table">
              <thead>
                <tr>
                  <th scope="col">Version</th>
                  <th scope="col">Devices</th>
                </tr>
              </thead>
              <tbody>
                {r.agents.map((a) => (
                  <tr key={a.version}>
                    <td>{a.version}</td>
                    <td>{n(a.devices)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {r.agentsNote && <div className="atlas-note">{r.agentsNote}</div>}
          </div>
        )}

        {r.problems.length > 0 && (
          <div className="atlas-note" role="status" style={{ marginTop: 12 }}>
            Parts not read on the last run: {r.problems.join(', ')}.
          </div>
        )}
      </>
    );
  }

  const metaParts: string[] = [];
  if (data?.connection?.name) metaParts.push(data.connection.name);
  if (data?.reading?.customerId) metaParts.push(`CID ${data.reading.customerId}`);
  const checked = data?.reading ? atlasTime(data.reading.checkedAt) : null;
  if (checked) metaParts.push(`Read ${checked} UTC`);

  return (
    <section className="card" aria-label="Snow License Manager">
      <div className="card-header">
        <h3 style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <Server size={16} aria-hidden="true" /> Snow License Manager (SLM / SPE)
        </h3>
        {metaParts.length > 0 && <span className="orbit-empty" style={{ margin: 0 }}>{metaParts.join(' · ')}</span>}
      </div>
      <div className="card-body">{body}</div>
    </section>
  );
};
