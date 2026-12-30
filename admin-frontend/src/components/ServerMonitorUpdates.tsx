import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { confirmDialog } from '../utils/confirmDialog';
import { MonitorSettings, ServerMonitorSettingsDialog, SettingsChange } from './ServerMonitorSettingsDialog';

interface Release {
  version: string;
  state: 'Testing' | 'Released';
  paused: boolean;
  builtAt: string;
  healthyTestServers: number;
}

interface Server {
  id: string;
  serverName: string;
  customers: string[];
  updatesOff: boolean;
  agentVersion: string | null;
  updateVersion: string | null;
  updateState: 'downloading' | 'installing' | 'healthy' | 'rolledBack' | 'failed' | null;
  updateError: string | null;
  settingsError: string | null;
  settingsRevision: number;
  appliedRevision: number;
  testGroup: boolean;
  installNow: boolean;
  blocked: boolean;
  reported: MonitorSettings | null;
  pending: MonitorSettings | null;
}

interface Updates {
  demo: boolean;
  signedReleases: boolean;
  release: Release | null;
  downloaded: { version: string; builtAt: string } | null;
  servers: Server[];
  customers: { id: string; name: string; updatesOn: boolean }[];
}

const STATE = { downloading: 'Downloading', installing: 'Installing', healthy: 'Healthy', rolledBack: 'Rolled back', failed: 'Failed' } as const;

const date = (iso: string) => new Date(iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });

/** This release can go to this server: the same rule decides the Install now button. */
const canInstall = (s: Server, release: Release | null) =>
  !!release && !release.paused && !s.blocked && !!s.agentVersion && s.agentVersion !== release.version && (release.state === 'Released' || s.testGroup);

/** Releases, per-server updates and settings, and which customers get updates (issue #755). */
export const ServerMonitorUpdates: React.FC = () => {
  const [data, setData] = useState<Updates | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [selected, setSelected] = useState<string[]>([]);
  const [editing, setEditing] = useState<Server[] | null>(null);

  const load = () =>
    adminApi
      .get<Updates>('/api/server-monitor/updates')
      .then((d) => setData(d.servers ? d : null))
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  /** Runs one change and reloads. Returns why it failed, or null. */
  const run = async (call: () => Promise<{ message?: string }>): Promise<string | null> => {
    setBusy(true);
    setError('');
    setMessage('');
    try {
      setMessage((await call()).message ?? '');
      await load();
      return null;
    } catch (e) {
      setError((e as Error).message);
      return (e as Error).message;
    } finally {
      setBusy(false);
    }
  };
  const post = (path: string, body?: unknown) => run(() => adminApi.post(`/api/server-monitor/${path}`, body));
  const put = (path: string, body: unknown) => run(() => adminApi.put(`/api/server-monitor/${path}`, body));

  if (!data) return error ? <p role="alert">Could not load updates: {error}</p> : <p>Loading updates…</p>;

  const { release, downloaded, servers, customers } = data;
  const off = busy || data.demo;
  const chosen = servers.filter((s) => selected.includes(s.id));

  const releaseToEveryone = async () => {
    const ok = await confirmDialog({
      title: `Release ${release!.version} to everyone?`,
      message: 'Every server with updates on installs it between 20:00 and 06:00 UK time.',
      confirmLabel: 'Release to everyone',
    });
    if (ok) await post(`release/${release!.version}/everyone`);
  };

  const installNow = async (targets: Server[]) => {
    if (targets.length > 1) {
      const ok = await confirmDialog({
        title: `Install now on ${targets.length} servers?`,
        message: 'They install at their next check-in, without waiting for the night.',
        confirmLabel: 'Install now',
      });
      if (!ok) return;
    }
    await post('servers/install-now', { serverIds: targets.map((s) => s.id) });
  };

  const saveSettings = (change: SettingsChange) => put('servers/settings', { serverIds: editing!.map((s) => s.id), ...change });

  return (
    <>
      {data.demo && <p role="note">Updates and settings are off while Sync and ORBIT show demo data.</p>}
      <div role="status">{message}</div>
      {error && <p role="alert">{error}</p>}

      <h3>Release</h3>
      {!data.signedReleases && <p>Signed releases aren&apos;t set up yet, so nothing can be sent to servers.</p>}
      {release ? (
        <p>
          <strong>Version {release.version}</strong>, built {date(release.builtAt)}:{' '}
          {release.state === 'Testing' ? `with the test group (${release.healthyTestServers} healthy)` : 'released to everyone'}
          {release.paused && ' · paused'}
        </p>
      ) : (
        <p>No release is being sent out.</p>
      )}
      {downloaded && <p>Version {downloaded.version}, built {date(downloaded.builtAt)}, is ready to approve.</p>}
      <div className="btn-row">
        <button type="button" className="btn" disabled={off || !data.signedReleases} onClick={() => post('release/check')}>
          Check for new release
        </button>
        {downloaded && (
          <button type="button" className="btn btn-primary" disabled={off} onClick={() => post(`release/${downloaded.version}/test`)}>
            Approve {downloaded.version} for test group
          </button>
        )}
        {release?.state === 'Testing' && (
          <button type="button" className="btn btn-primary" disabled={off || release.healthyTestServers === 0} onClick={releaseToEveryone}>
            Release to everyone
          </button>
        )}
        {release && (
          <button type="button" className="btn" disabled={off} onClick={() => post(`release/${release.version}/${release.paused ? 'resume' : 'pause'}`)}>
            {release.paused ? 'Resume' : 'Pause'}
          </button>
        )}
      </div>
      {release?.state === 'Testing' && release.healthyTestServers === 0 && (
        <p className="muted">Release to everyone opens once a test server is healthy on {release.version}.</p>
      )}

      <h3>Updates and settings</h3>
      {servers.length === 0 ? (
        <p>No servers yet.</p>
      ) : (
        <>
          <div className="btn-row">
            <button type="button" className="btn" disabled={off || chosen.length === 0} onClick={() => setEditing(chosen)}>
              Change settings ({chosen.length})
            </button>
            <button type="button" className="btn" disabled={off || chosen.length === 0 || !release || release.paused} onClick={() => installNow(chosen)}>
              Install now ({chosen.length})
            </button>
          </div>
          <div className="table-wrap" tabIndex={0} role="region" aria-label="Server updates">
            <table>
              <thead>
                <tr>
                  <th>Select</th>
                  <th>Server</th>
                  <th>Version</th>
                  <th>Update</th>
                  <th>Settings</th>
                  <th>Test group</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {servers.map((s) => (
                  <tr key={s.id}>
                    <td>
                      <input
                        type="checkbox"
                        aria-label={`Select ${s.serverName}`}
                        checked={selected.includes(s.id)}
                        disabled={!s.agentVersion}
                        onChange={(e) => setSelected(e.target.checked ? [...selected, s.id] : selected.filter((id) => id !== s.id))}
                      />
                    </td>
                    <td>
                      {s.serverName}
                      {s.customers.length > 0 && <div className="muted">{s.customers.join(', ')}</div>}
                      {s.updatesOff && <span className="pill pill-muted">Updates off</span>}
                    </td>
                    <td>{s.agentVersion ?? <span className="pill pill-muted">Needs a manual install</span>}</td>
                    <td>
                      {s.updateState && `${STATE[s.updateState]} (${s.updateVersion})`}
                      {s.updateError && <div>{s.updateError}</div>}
                      {canInstall(s, release) && !s.updatesOff && s.updateVersion !== release?.version ? (
                        <div className="muted">{s.installNow ? `Installing ${release?.version} at the next check-in` : `${release?.version} waits for 20:00 to 06:00 (UK)`}</div>
                      ) : (
                        !s.updateState && '-'
                      )}
                    </td>
                    <td>
                      {s.settingsRevision === 0 ? '-' : s.appliedRevision >= s.settingsRevision ? `Applied (${s.appliedRevision})` : `Waiting (${s.settingsRevision})`}
                      {s.settingsError && <div>Not applied: {s.settingsError}</div>}
                    </td>
                    <td>
                      <input
                        type="checkbox"
                        aria-label={`${s.serverName} in the test group`}
                        checked={s.testGroup}
                        disabled={off}
                        onChange={(e) => put('servers/test-group', { serverIds: [s.id], testGroup: e.target.checked })}
                      />
                    </td>
                    <td>
                      {s.agentVersion && (
                        <div className="btn-row">
                          <button type="button" className="btn btn-sm" disabled={off} onClick={() => setEditing([s])} aria-label={`Settings for ${s.serverName}`}>
                            Settings
                          </button>
                          {canInstall(s, release) && (
                            <button type="button" className="btn btn-sm" disabled={off || s.installNow} onClick={() => installNow([s])} aria-label={`Install now on ${s.serverName}`}>
                              Install now
                            </button>
                          )}
                          {s.blocked && (
                            <button type="button" className="btn btn-sm" disabled={off} onClick={() => post('servers/retry', { serverIds: [s.id] })} aria-label={`Retry ${s.serverName}`}>
                              Retry
                            </button>
                          )}
                        </div>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}

      {customers.length > 0 && (
        <>
          <h3>Customers</h3>
          <p className="muted">Switch updates off for a customer and no server they use is updated, shared servers included. Settings can still be changed.</p>
          <ul className="plain-list">
            {customers.map((c) => (
              <li key={c.id}>
                <label>
                  <input type="checkbox" checked={c.updatesOn} disabled={off} onChange={(e) => put(`customers/${c.id}`, { updatesOn: e.target.checked })} /> Updates for {c.name}
                </label>
              </li>
            ))}
          </ul>
        </>
      )}

      {editing && (
        <ServerMonitorSettingsDialog
          serverNames={editing.map((s) => s.serverName)}
          reported={editing.length === 1 ? editing[0].reported : null}
          pending={editing.length === 1 ? editing[0].pending : null}
          onSave={saveSettings}
          onClose={() => setEditing(null)}
        />
      )}
    </>
  );
};
