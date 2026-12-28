import React, { useEffect, useRef, useState, useCallback } from 'react';
import { RefreshCw, X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { AuditLogItem } from '../types';
import { useOnChange } from '../hooks/useOnChange';
import { auditTarget } from '../utils/auditTarget';
import { appLabel } from '../utils/appLabel';
import { Combobox } from '../components/Combobox';
import { TabPanel, Tabs } from '../components/Tabs';
import { useTabParam } from '../hooks/useTabParam';

interface AuditLogPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

// One log each for SAMSync and ORBIT. Everything also has the admin console's own changes and the background jobs
const LOGS = [
  { id: 'samsync', label: 'Sync audit', intro: 'What people did in Sync, including signing in.' },
  { id: 'orbit', label: 'ORBIT audit', intro: 'What people did in ORBIT, including signing in.' },
  { id: 'everything', label: 'Everything', intro: 'Both apps, plus the Admin console and automation.' },
] as const;

export const AuditLogPage: React.FC<AuditLogPageProps> = ({ onToast }) => {
  const [items, setItems] = useState<AuditLogItem[]>([]);
  const [total, setTotal] = useState(0);
  const [log, setLog] = useTabParam(LOGS.map((l) => l.id));
  // The source filter of the Everything log
  const [everyApp, setEveryApp] = useState('');
  const sourceApp = log === 'everything' ? everyApp : log;
  const [search, setSearch] = useState('');
  const [offset, setOffset] = useState(0);
  const [selected, setSelected] = useState<AuditLogItem | null>(null);
  const limit = 50;
  const latest = useRef(0);

  const searchRef = useRef(search);
  const fetchPage = useCallback((nextOffset: number) => {
    const request = ++latest.current; // a slow answer for one log must never show under another
    const qs = new URLSearchParams();
    if (sourceApp) qs.set('sourceApp', sourceApp);
    if (searchRef.current.trim()) qs.set('search', searchRef.current.trim());
    qs.set('limit', String(limit));
    qs.set('offset', String(nextOffset));

    return adminApi
      .get<{ total: number; items: AuditLogItem[] }>(`/api/audit?${qs.toString()}`)
      .then((res) => {
        if (request !== latest.current) return;
        setItems(res.items);
        setTotal(res.total);
      })
      .catch((err) => {
        if (request !== latest.current) return;
        onToast(err instanceof ApiError ? err.message : 'Failed to load audit log.', 'error');
      });
  }, [sourceApp, onToast]);
  const load = (nextOffset = offset) => fetchPage(nextOffset);

  const reconnects = useReconnectCount();
  // Another log never shows the last one's rows, whether it was picked here or from a link
  useOnChange(log, () => {
    setItems([]);
    setTotal(0);
    setEveryApp('');
  });
  useOnChange(`${log} ${sourceApp} ${reconnects}`, () => setOffset(0));
  useEffect(() => {
    void fetchPage(0);
  }, [fetchPage, reconnects, log]);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Audit Log</h1>
          <p>{LOGS.find((l) => l.id === log)?.intro}</p>
        </div>
        <button type="button" className="btn" onClick={() => void load(offset)}>
          <RefreshCw size={14} />
          <span>Refresh</span>
        </button>
      </div>

      <Tabs label="Audit log" active={log} onChange={setLog} tabs={[...LOGS]} />

      <TabPanel tab={log}>
      <div className="card">
        <div className="card-header">
          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', flex: 1 }}>
            {log === 'everything' && (
              <Combobox aria-label="Source app" value={sourceApp} onChange={(e) => setEveryApp(e.target.value)} style={{ maxWidth: 180 }}>
                <option value="">All Source Apps</option>
                <option value="admin">admin</option>
                <option value="samsync">Sync</option>
                <option value="orbit">orbit</option>
                <option value="automation">automation</option>
              </Combobox>
            )}
            <input aria-label="Search action, table, or diff JSON..."
              type="text"
              placeholder="Search action, table, or diff JSON..."
              value={search}
              onChange={(e) => {
                searchRef.current = e.target.value;
                setSearch(e.target.value);
              }}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  setOffset(0);
                  void load(0);
                }
              }}
              style={{ maxWidth: 320 }}
            />
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => {
                setOffset(0);
                void load(0);
              }}
            >
              Filter
            </button>
          </div>
          <span style={{ fontSize: 12.5, color: 'var(--muted)' }} className="tabular">
            {total} matching record(s)
          </span>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Timestamp</th>
                <th>App</th>
                <th>Actor</th>
                <th>Action</th>
                <th>Target</th>
                <th>Diff</th>
              </tr>
            </thead>
            <tbody>
              {items.length === 0 && (
                <tr><td colSpan={6} style={{ color: 'var(--muted)' }}>No matching audit entries.</td></tr>
              )}
              {items.map((item) => (
                <tr key={item.id}>
                  <td className="mono">{new Date(item.occurredAt).toLocaleString()}</td>
                  <td><span className="pill pill-info">{appLabel(item.sourceApp)}</span></td>
                  <td>
                    <div>{item.actorName}</div>
                    {item.actorEmail && <div className="mono" style={{ fontSize: 11, color: 'var(--muted)' }}>{item.actorEmail}</div>}
                  </td>
                  <td className="mono">{item.action}</td>
                  <td title={`${item.entitySchema}.${item.entityTable}`}>{auditTarget(item)}</td>
                  <td>
                    <button type="button" className="btn btn-sm" onClick={() => setSelected(item)}>Inspect</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div style={{ display: 'flex', justifyContent: 'space-between', marginTop: 12 }}>
          <button
            type="button"
            className="btn btn-sm"
            disabled={offset === 0}
            onClick={() => {
              const next = Math.max(0, offset - limit);
              setOffset(next);
              void load(next);
            }}
          >
            Previous
          </button>
          <button
            type="button"
            className="btn btn-sm"
            disabled={offset + limit >= total}
            onClick={() => {
              const next = offset + limit;
              setOffset(next);
              void load(next);
            }}
          >
            Next
          </button>
        </div>
      </div>

      </TabPanel>

      {selected && (
        <div className="modal-backdrop">
          <div className="modal">
            <div className="modal-header">
              <h2 className="mono">{selected.action}</h2>
              <button type="button" className="btn btn-sm" onClick={() => setSelected(null)} aria-label="Close"><X size={14} /></button>
            </div>
            <div style={{ fontSize: 12.5, color: 'var(--text-secondary)', marginBottom: 10 }}>
              Actor: <strong>{selected.actorName}</strong> ({selected.actorEmail || 'system'}) &bull; App:{' '}
              <span className="mono">{appLabel(selected.sourceApp)}</span> &bull; Entity:{' '}
              <span className="mono">{selected.entitySchema}.{selected.entityTable}</span>
            </div>
            <pre
              className="mono"
              style={{
                background: 'var(--surface-alt)',
                border: '1px solid var(--border)',
                borderRadius: 8,
                padding: 12,
                overflowX: 'auto',
                fontSize: 12,
                margin: 0,
              }}
            >
              {(() => {
                try {
                  return JSON.stringify(JSON.parse(selected.diffJson || '{}'), null, 2);
                } catch {
                  return selected.diffJson;
                }
              })()}
            </pre>
          </div>
        </div>
      )}
    </div>
  );
};
