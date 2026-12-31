import React, { useEffect, useState } from 'react';
import { fetchWithFallback } from '../../api/client';
import { useRole } from '../../auth/RoleContext';
import { formatDate, formatDateTime } from '../../utils/localDate';
import type { HealthStatus, MasterServer, ServerHistoryDay } from '../../types';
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

/** Each day's highest reading as a share of the whole, on a fixed 0 to 100 scale. The words say the same as the line. */
const Trend: React.FC<{ label: string; points: { date: string; pct: number }[] }> = ({ label, points }) => {
  const start = Date.parse(points[0].date);
  const span = Date.parse(points[points.length - 1].date) - start || 1;
  const top = points.reduce((a, b) => (b.pct > a.pct ? b : a));
  return (
    <li className="srv-row srv-trend">
      <span>{label}</span>
      <svg aria-hidden="true" viewBox="0 0 200 36" preserveAspectRatio="none">
        <line x1="0" x2="200" y1="35" y2="35" stroke="var(--border)" vectorEffect="non-scaling-stroke" />
        <polyline
          fill="none"
          stroke="currentColor"
          strokeWidth="2"
          vectorEffect="non-scaling-stroke"
          points={points.map((p) => `${((200 * (Date.parse(p.date) - start)) / span).toFixed(1)},${(35 - (34 * Math.min(p.pct, 100)) / 100).toFixed(1)}`).join(' ')}
        />
      </svg>
      <span className="srv-value">
        Highest {Math.round(top.pct)}% on {formatDate(top.date)}
      </span>
    </li>
  );
};

const History: React.FC<{ server: MasterServer }> = ({ server }) => {
  const { role } = useRole();
  const [days, setDays] = useState<ServerHistoryDay[]>([]);
  useEffect(() => {
    let current = true;
    void fetchWithFallback<ServerHistoryDay[]>(`/servers/${encodeURIComponent(server.id)}/history`, role, [])
      .then((r) => current && setDays(r.fromApi ? r.data : []))
      .catch(() => current && setDays([]));
    return () => {
      current = false;
    };
  }, [server.id, role]);
  if (days.length < 2) return null;
  return (
    <Section id="srv-history" title="Last 30 days, highest each day">
      <ul className="srv-rows">
        <Trend label="CPU" points={days.map((d) => ({ date: d.date, pct: d.cpuPeakPercent }))} />
        {server.ramGb > 0 && <Trend label="RAM" points={days.map((d) => ({ date: d.date, pct: (d.ramPeakGb / server.ramGb) * 100 }))} />}
      </ul>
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
      {reported && server.id && <History server={server} />}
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
