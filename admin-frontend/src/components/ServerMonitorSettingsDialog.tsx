import React, { useState } from 'react';
import { X } from 'lucide-react';

export interface MonitorSettings {
  intervalSeconds: number;
  purpose: string;
  services: string[];
  folders: { path: string; isErrorFolder: boolean }[];
}

export interface SettingsChange {
  intervalSeconds?: number;
  purpose?: string;
  services?: string[];
  folders?: MonitorSettings['folders'];
}

// KEEP IN STEP with MonitorRules.Roles
const ROLES = ['SLM', 'Snow Inventory Server', 'Snow DB', 'Snow Gateway', 'SIM', 'Snow Extender'];

type Field = 'interval' | 'purpose' | 'services' | 'folders';

const lines = (text: string) => text.split('\n').map((l) => l.trim()).filter(Boolean);
const paths = (s: MonitorSettings, isErrorFolder: boolean) => s.folders.filter((f) => f.isErrorFolder === isErrorFolder).map((f) => f.path);
const list = (items: string[]) => items.join(', ') || 'none';
const describe: Record<Field, (s: MonitorSettings) => string> = {
  interval: (s) => (s.intervalSeconds ? `${s.intervalSeconds} seconds` : 'not known'),
  purpose: (s) => s.purpose,
  services: (s) => list(s.services),
  folders: (s) => `watched: ${list(paths(s, false))}; error folders: ${list(paths(s, true))}`,
};

/** Changes settings on one server, or on several at once. Only the ticked fields are sent. */
export const ServerMonitorSettingsDialog: React.FC<{
  serverNames: string[];
  reported?: MonitorSettings | null;
  pending?: MonitorSettings | null;
  onSave: (change: SettingsChange) => Promise<string | null>;
  onClose: () => void;
}> = ({ serverNames, reported, pending, onSave, onClose }) => {
  const start = pending ?? reported;
  const [change, setChange] = useState<Record<Field, boolean>>({ interval: false, purpose: false, services: false, folders: false });
  const [interval, setIntervalSeconds] = useState(String(start?.intervalSeconds || 300));
  const [purpose, setPurpose] = useState(start?.purpose ?? ROLES[0]);
  const [services, setServices] = useState(start?.services.join('\n') ?? '');
  const [queues, setQueues] = useState(start ? paths(start, false).join('\n') : '');
  const [errors, setErrors] = useState(start ? paths(start, true).join('\n') : '');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    const failed = await onSave({
      ...(change.interval && { intervalSeconds: Number(interval) }),
      ...(change.purpose && { purpose }),
      ...(change.services && { services: lines(services) }),
      ...(change.folders && {
        folders: [...lines(queues).map((path) => ({ path, isErrorFolder: false })), ...lines(errors).map((path) => ({ path, isErrorFolder: true }))],
      }),
    });
    setBusy(false);
    if (failed) setError(failed);
    else onClose();
  };

  const section = (field: Field, label: string, inputs: React.ReactNode) => (
    <fieldset className="modal-section">
      <legend>
        <label>
          <input type="checkbox" checked={change[field]} onChange={(e) => setChange({ ...change, [field]: e.target.checked })} /> Change {label}
        </label>
      </legend>
      {serverNames.length === 1 && (
        <p className="muted">
          Reports now: {reported ? describe[field](reported) : 'nothing yet'}
          {pending && <><br />Waiting to be applied: {describe[field](pending)}</>}
        </p>
      )}
      {change[field] && inputs}
    </fieldset>
  );

  const area = (id: string, label: string, value: string, set: (v: string) => void) => (
    <div className="field">
      <label htmlFor={id}>{label}, one per line</label>
      <textarea id={id} rows={4} value={value} onChange={(e) => set(e.target.value)} />
    </div>
  );

  return (
    <div className="modal-backdrop" onKeyDown={(e) => e.key === 'Escape' && onClose()}>
      <div className="modal modal-wide" role="dialog" aria-modal="true" aria-labelledby="monitor-settings-title">
        <div className="modal-header">
          <h2 id="monitor-settings-title">Settings for {serverNames.length === 1 ? serverNames[0] : `${serverNames.length} servers`}</h2>
          <button type="button" className="btn btn-sm" onClick={onClose} aria-label="Close" autoFocus><X size={14} /></button>
        </div>
        <form onSubmit={save}>
          <div className="modal-body">
            <p>Only the ticked settings change. Sign-ins and database connections stay on the server and can&apos;t be changed from here.</p>
            {section('interval', 'check-in interval', (
              <div className="field">
                <label htmlFor="monitor-interval">Seconds between check-ins (60 to 3600)</label>
                <input id="monitor-interval" type="number" min={60} max={3600} required value={interval} onChange={(e) => setIntervalSeconds(e.target.value)} />
              </div>
            ))}
            {section('purpose', 'role', (
              <div className="field">
                <label htmlFor="monitor-role">Role</label>
                <select id="monitor-role" value={purpose} onChange={(e) => setPurpose(e.target.value)}>
                  {ROLES.map((r) => <option key={r}>{r}</option>)}
                </select>
              </div>
            ))}
            {section('services', 'watched services', area('monitor-services', 'Windows service names', services, setServices))}
            {section('folders', 'watched folders', (
              <>
                {area('monitor-queues', 'Watched folders (full paths on a local drive)', queues, setQueues)}
                {area('monitor-errors', 'Error folders', errors, setErrors)}
              </>
            ))}
            {error && <p role="alert">{error}</p>}
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>Cancel</button>
            <button type="submit" className="btn btn-primary" disabled={busy || !Object.values(change).some(Boolean)}>Send settings</button>
          </div>
        </form>
      </div>
    </div>
  );
};
