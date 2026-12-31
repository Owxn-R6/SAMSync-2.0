import React from 'react';
import { formatDateTime } from '../../utils/localDate';
import type { HealthStatus, MasterServer } from '../../types';
import {
  diskRag,
  formatCheckInAge,
  loadRag,
  ragBadgeClass,
  serverAlerts,
  serviceRag,
  sortAlerts,
  worstServerStatus,
  type ServerAlert,
} from '../../utils/serverHealth';

const SEVERITY_WORD: Record<HealthStatus, string> = { Red: 'Critical', Amber: 'Warning', Green: 'OK' };
const RANK: Record<HealthStatus, number> = { Red: 0, Amber: 1, Green: 2 };

const rowClass = (rag: HealthStatus) => `srv-row${rag === 'Green' ? '' : ` is-${rag.toLowerCase()}`}`;

const Badge: React.FC<{ rag: HealthStatus }> = ({ rag }) => (
  <span className={`badge ${ragBadgeClass(rag)}`}>{SEVERITY_WORD[rag]}</span>
);

const Section: React.FC<{ id: string; title: string; focusable?: boolean; children: React.ReactNode }> = ({
  id,
  title,
  focusable,
  children,
}) => (
  <section className="srv-section" aria-labelledby={id} tabIndex={focusable ? 0 : undefined}>
    <h4 id={id}>{title}</h4>
    {children}
  </section>
);

interface Reading {
  key: string;
  label: string;
  value: string;
  rag: HealthStatus;
}

const Rows: React.FC<{ readings: Reading[] }> = ({ readings }) => (
  <ul className="srv-rows">
    {readings.map((r) => (
      <li key={r.key} className={rowClass(r.rag)}>
        <Badge rag={r.rag} />
        <span className="srv-name">{r.label}</span>
        <span className="srv-value">{r.value}</span>
      </li>
    ))}
  </ul>
);

/** Problem rows first and always shown; healthy rows fold away under a count when `healthy` names them. */
const Group: React.FC<{ id: string; title: string; readings: Reading[]; healthy?: (n: number) => string }> = ({
  id,
  title,
  readings,
  healthy,
}) => {
  if (readings.length === 0) return null;
  const sorted = [...readings].sort((a, b) => RANK[a.rag] - RANK[b.rag]);
  const fine = healthy ? sorted.filter((r) => r.rag === 'Green') : [];
  const shown = sorted.slice(0, sorted.length - fine.length);
  return (
    <Section id={id} title={title}>
      {shown.length > 0 && <Rows readings={shown} />}
      {healthy && fine.length > 0 && (
        <details>
          <summary>{healthy(fine.length)}</summary>
          <Rows readings={fine} />
        </details>
      )}
    </Section>
  );
};

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

const Summary: React.FC<{ server: MasterServer; alerts: ServerAlert[] }> = ({ server, alerts }) => {
  const checkIn = formatCheckInAge(server.lastTelemetryAt);
  const reported = Boolean(server.lastTelemetryAt);
  const rag = worstServerStatus(server);
  const red = alerts.filter((a) => a.severity === 'Red').length;
  const amber = alerts.length - red;
  const reason = !reported
    ? 'Never reported: Sync has not had a check-in from this server.'
    : checkIn.state === 'Offline'
      ? `Offline: last check-in ${checkIn.text}, more than 30 minutes ago.`
      : checkIn.state === 'Stale'
        ? `Late: last check-in ${checkIn.text}, more than 15 minutes ago.`
        : `Reporting: last check-in ${checkIn.text}.`;
  // Focusable so the drawer opens here, not on the first link further down
  return (
    <Section id="srv-summary" title="Status" focusable>
      <ul className="summary-strip">
        <li>
          {!reported && rag === 'Green' ? <span className="badge badge-gray">No data</span> : <Badge rag={rag} />}
        </li>
        <li>
          <span className="summary-label">Last heartbeat</span>
          {reported ? `${formatDateTime(server.lastTelemetryAt)} (${checkIn.text})` : 'Never'}
        </li>
        <li>
          <span className="summary-label">Open alerts</span>
          {alerts.length === 0 ? 'None' : `${red} critical, ${amber} warning`}
        </li>
      </ul>
      <strong>{reason}</strong>
      {alerts.length > 0 && <div>Worst problem: {alerts[0].what} ({alerts[0].where}).</div>}
      {!reported && (
        <div>Check the Sync URL and API client in the Configurator, and that the server can reach Sync over outbound HTTPS.</div>
      )}
      {(checkIn.state === 'Offline' || checkIn.state === 'Stale') && (
        <div>The readings below are from the last check-in.</div>
      )}
    </Section>
  );
};

/** What Sync knows about a saved server's health: summary, alerts, then the readings its monitor sent. */
export const ServerPanel: React.FC<{ server: MasterServer }> = ({ server }) => {
  const alerts = sortAlerts(serverAlerts(server));
  const reported = Boolean(server.lastTelemetryAt);
  const ramPct = server.ramGb > 0 ? Math.round((server.ramUsageGb / server.ramGb) * 100) : null;
  const db = server.database;

  const resources: Reading[] = reported
    ? [
        { key: 'cpu', label: 'CPU', value: `${server.cpuUsagePercent}% used`, rag: loadRag(server.cpuUsagePercent) },
        {
          key: 'ram',
          label: 'RAM',
          value: `${server.ramUsageGb} of ${server.ramGb} GB used${ramPct === null ? '' : ` (${ramPct}%)`}`,
          rag: loadRag(ramPct === null ? 0 : (server.ramUsageGb / server.ramGb) * 100),
        },
        ...server.drives.map((d) => ({
          key: `disk-${d.driveName}`,
          label: `Disk ${d.driveName}`,
          value: `${d.freeGb} of ${d.totalGb} GB free`,
          rag: diskRag(d),
        })),
      ]
    : [];

  const services: Reading[] = server.services.map((s) => ({
    key: s.serviceName,
    label: s.serviceName,
    value: s.status,
    rag: serviceRag(s.status),
  }));

  const folders: Reading[] = (server.folders ?? []).map((f) => ({
    key: f.path,
    label: `${f.isErrorFolder ? 'Error' : 'Queue'} folder ${f.path}`,
    value: `${plural(f.fileCount, 'file', 'files')}${f.oldestFileAgeMinutes != null ? `, oldest ${f.oldestFileAgeMinutes} min` : ''}`,
    rag: f.status,
  }));

  const probe: Reading[] = db
    ? [
        {
          key: 'connection',
          label: 'Connection',
          value: `${db.reachable ? 'Reachable' : 'Unreachable'}${db.latencyMs != null ? `, ${db.latencyMs} ms` : ''}${db.error ? `: ${db.error}` : ''}`,
          rag: !db.reachable ? 'Red' : (db.latencyMs ?? 0) >= 1000 ? 'Amber' : 'Green',
        },
        ...db.databases.map((d) => ({
          key: `db-${d.name}`,
          label: `Database ${d.name}`,
          value: d.state,
          rag: (d.state.toUpperCase() === 'ONLINE' ? 'Green' : 'Red') as HealthStatus,
        })),
      ]
    : [];

  const facts: [string, string][] = [
    [
      'Expected check-in',
      server.checkInSeconds
        ? `Every ${server.checkInSeconds % 60 ? `${server.checkInSeconds} seconds` : server.checkInSeconds === 60 ? 'minute' : `${server.checkInSeconds / 60} minutes`}`
        : 'Every 5 minutes unless the monitor is set otherwise (it is too old to say)',
    ],
    ['Agent version', server.monitorVersion ?? 'Not known (the monitor is too old to say)'],
    [
      'Record created',
      `${formatDateTime(server.createdAt)} ${server.createdByName ? `by ${server.createdByName}` : '(registered by its monitor)'}`,
    ],
    [
      'Last refused check-in',
      server.lastRejectedAt
        ? `${formatDateTime(server.lastRejectedAt)}: ${server.lastRejectedReason}`
        : 'None recorded (failed sign-ins are not recorded)',
    ],
  ];

  return (
    <div className="srv-panel">
      <Summary server={server} alerts={alerts} />

      <Section id="srv-alerts" title={`Alerts (${alerts.length})`}>
        {alerts.length === 0 ? (
          <div>No active server alerts reported.</div>
        ) : (
          <ol className="srv-rows">
            {alerts.map((a) => (
              <li key={a.issue} className={rowClass(a.severity)}>
                <Badge rag={a.severity} />
                <span className="srv-name">
                  <strong>{a.what}</strong>
                  <span className="srv-meta">
                    {a.where} · {a.atLabel}
                    {a.at && ` ${formatDateTime(a.at)}`}
                  </span>
                </span>
              </li>
            ))}
          </ol>
        )}
      </Section>

      <Group id="srv-resources" title="CPU, RAM and disks" readings={resources} />
      <Group id="srv-services" title="Windows services" readings={services} healthy={(n) => `${plural(n, 'service', 'services')} running`} />
      <Group id="srv-folders" title="Folder queues" readings={folders} healthy={(n) => `${plural(n, 'folder', 'folders')} OK`} />
      <Group id="srv-sql" title="SQL probe" readings={probe} healthy={(n) => `${plural(n, 'SQL check', 'SQL checks')} OK`} />

      <Section id="srv-monitor" title="Monitor details">
        <dl className="srv-facts">
          {facts.map(([label, value]) => (
            <React.Fragment key={label}>
              <dt>{label}</dt>
              <dd>{value}</dd>
            </React.Fragment>
          ))}
        </dl>
        {reported && <div className="srv-meta">The monitor&apos;s next check-in overwrites Purpose, Operating System and RAM.</div>}
      </Section>
    </div>
  );
};
