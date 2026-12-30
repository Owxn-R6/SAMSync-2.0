import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Download, ExternalLink } from 'lucide-react';
import { adminApi } from '../api/adminApi';
import { ServerMonitorUpdates } from './ServerMonitorUpdates';

// The rolling release published by .github/workflows/service-monitor-msi.yml
const MSI_URL = 'https://github.com/Owxn-R6/SAMSync-2.0/releases/download/service-monitor-latest/SyncServiceMonitor-win-x64.msi';

const SILENT_INSTALL = `msiexec /i SyncServiceMonitor-win-x64.msi /qn \`
  SYNC_BASE_URL="https://sync.example.com" \`
  CLIENT_ID="cli-replace-with-client-id" \`
  CLIENT_SECRET="REPLACE_WITH_CLIENT_SECRET" \`
  SERVER_NAME="SERVER01" \`
  SERVER_ID="00000000-0000-0000-0000-000000000000" \`
  PURPOSE="SLM" \`
  APPLY_PRESET="1" \`
  INTERVAL_SECONDS="300"`;

interface ServerStatus {
  serverName: string;
  purpose: string;
  accountName: string | null;
  lastHeartbeat: string | null;
  status: 'ok' | 'late' | 'never';
}

const STATUS = { ok: ['OK', 'green'], late: ['Late', 'amber'], never: ['Never', 'muted'] } as const;

const relative = new Intl.RelativeTimeFormat('en-GB', { numeric: 'auto' });
const ago = (iso: string) => {
  const minutes = Math.round((Date.parse(iso) - Date.now()) / 60_000);
  if (minutes > -60) return relative.format(minutes, 'minute');
  if (minutes > -48 * 60) return relative.format(Math.round(minutes / 60), 'hour');
  return relative.format(Math.round(minutes / 1440), 'day');
};

/** Whether the installed monitors are reporting. A server is late 30 minutes after its last heartbeat. */
const ServerMonitorStatus: React.FC = () => {
  const [servers, setServers] = useState<ServerStatus[] | null>(null);
  const [error, setError] = useState('');

  useEffect(() => {
    adminApi
      .get<{ servers: ServerStatus[] }>('/api/server-monitor/status')
      .then((r) => setServers(r.servers))
      .catch((e: Error) => setError(e.message));
  }, []);

  if (error) return <p role="alert">Could not load server status: {error}</p>;
  if (!servers) return <p>Loading server status…</p>;

  const last = servers.map((s) => s.lastHeartbeat).filter((t): t is string => !!t).sort((a, b) => Date.parse(b) - Date.parse(a))[0];
  return (
    <>
      {last ? (
        <p>
          <strong>
            Servers reporting: {servers.filter((s) => s.status === 'ok').length} of {servers.length} monitored · last heartbeat {ago(last)}
          </strong>
        </p>
      ) : (
        <p>No servers have reported yet.</p>
      )}
      {servers.length > 0 && (
        <div className="table-wrap" tabIndex={0} role="region" aria-label="Server status">
          <table>
            <thead>
              <tr>
                <th>Server</th>
                <th>Purpose</th>
                <th>Customer</th>
                <th>Last heartbeat</th>
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {servers.map((s) => (
                <tr key={s.serverName}>
                  <td>{s.serverName}</td>
                  <td>{s.purpose}</td>
                  <td>{s.accountName ?? '-'}</td>
                  <td>{s.lastHeartbeat ? <span title={new Date(s.lastHeartbeat).toLocaleString('en-GB')}>{ago(s.lastHeartbeat)}</span> : '-'}</td>
                  <td>
                    <span className={`pill pill-${STATUS[s.status][1]}`}>{STATUS[s.status][0]}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
};

export const ServerMonitorCard: React.FC<{ syncUrl?: string | null }> = ({ syncUrl }) => (
  <div className="card">
    <div className="card-header">
      <h2 className="card-title">Sync Service Monitor</h2>
      <a className="btn btn-primary" href={MSI_URL}>
        <Download size={14} aria-hidden="true" />
        <span>Download installer (.msi)</span>
      </a>
    </div>
    <p className="muted">A Windows agent that reports a server&apos;s health to Sync. Windows Server, run as administrator.</p>
    <ServerMonitorStatus />
    <ServerMonitorUpdates />
    <h3>Install on a new server</h3>
    <ol>
      <li>
        In Sync, open Estate Health, open the server and choose Monitor setup file. It makes the server&apos;s own sign-in, listed as
        &quot;Monitor for &lt;server&gt;&quot; on <Link to="/api-clients">API Access</Link>, so there is no API client to create by hand.
        {syncUrl && (
          <>
            {' '}
            <a href={`${syncUrl.replace(/\/$/, '')}/estate-health`} target="_blank" rel="noreferrer">
              Open Estate Health in Sync <ExternalLink size={12} aria-hidden="true" />
            </a>
          </>
        )}
      </li>
      <li>
        Run the installer and give it the full path of the .json file, or install silently. The file holds a secret, so delete it afterwards.
        <div className="code-block">
          <pre className="code-block-pre" tabIndex={0} aria-label="Silent install command">
            {SILENT_INSTALL}
          </pre>
        </div>
      </li>
    </ol>
  </div>
);
