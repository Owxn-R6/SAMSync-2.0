import React, { useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { adminApi } from '../api/adminApi';
import { LockedNotice } from '../components/LiveLock';
import { isLockedError } from '../hooks/useDataMode';
import {
  DbPreview,
  DbStructure,
  DbTable,
  formatBytes,
  isShared,
  Link,
  linksOf,
  matchesSearch,
  tableKey,
} from './databaseExplorer';

const NODE_W = 220;
const NODE_H = 28;
const GAP = 36;

const SchemaPill: React.FC<{ schema: string }> = ({ schema }) =>
  isShared(schema) ? (
    <span className="pill pill-info">shared by all apps</span>
  ) : (
    <span className="pill pill-muted">owned by {schema}</span>
  );

/** Tables that link to the selected one on the left, tables it links to on the right. Click one to move there. */
const RelationshipView: React.FC<{ table: DbTable; incoming: Link[]; outgoing: Link[]; onOpen: (key: string) => void }> = ({
  table,
  incoming,
  outgoing,
  onOpen,
}) => {
  const rows = Math.max(incoming.length, outgoing.length, 1);
  const height = rows * GAP + 12;
  const width = NODE_W * 3 + 120;
  const centerY = height / 2 - NODE_H / 2;
  const node = (link: Link, i: number, x: number) => {
    const y = 6 + i * GAP;
    return (
      <g
        key={`${x}-${link.fk.name}-${link.table}`}
        className="diagram-node"
        role="button"
        tabIndex={0}
        aria-label={`Open ${link.table}`}
        onClick={() => onOpen(link.table)}
        onKeyDown={(e) => {
          if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            onOpen(link.table);
          }
        }}
      >
        <title>{`${link.fk.columns.join(', ')} → ${link.fk.refColumns.join(', ')}`}</title>
        <line
          x1={x === 0 ? NODE_W : NODE_W * 2 + 120}
          y1={y + NODE_H / 2}
          x2={x === 0 ? NODE_W + 60 : NODE_W * 2 + 60}
          y2={centerY + NODE_H / 2}
          stroke="var(--border)"
        />
        <rect x={x} y={y} width={NODE_W} height={NODE_H} rx={6} fill="var(--surface)" stroke="var(--border)" />
        <text x={x + 8} y={y + 18} fontSize={12} fill="var(--text)" className="mono">
          {link.table.length > 32 ? `${link.table.slice(0, 31)}…` : link.table}
        </text>
      </g>
    );
  };
  return (
    <div className="table-wrap">
      <svg width={width} height={height} role="group" aria-label={`Relationships of ${tableKey(table)}`}>
        {incoming.map((l, i) => node(l, i, 0))}
        {outgoing.map((l, i) => node(l, i, NODE_W * 2 + 120))}
        <rect x={NODE_W + 60} y={centerY} width={NODE_W} height={NODE_H} rx={6} fill="var(--surface)" stroke="var(--accent)" strokeWidth={2} />
        <text x={NODE_W + 68} y={centerY + 18} fontSize={12} fontWeight={600} fill="var(--text)" className="mono">
          {tableKey(table)}
        </text>
      </svg>
      <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12, color: 'var(--muted)', maxWidth: width }}>
        <span>{incoming.length ? 'Linked from' : 'Nothing links here'}</span>
        <span>{outgoing.length ? 'Links to' : 'Links to nothing'}</span>
      </div>
    </div>
  );
};

/** Issue #441: the live database structure, read from PostgreSQL's catalog each time, with a read-only row preview. */
export const DatabaseExplorerPage: React.FC = () => {
  const [db, setDb] = useState<'live' | 'demo'>('live');
  const [data, setData] = useState<DbStructure | null>(null);
  const [error, setError] = useState('');
  const [locked, setLocked] = useState(false);
  const [search, setSearch] = useState('');
  const [history, setHistory] = useState<string[]>([]);
  const [preview, setPreview] = useState<DbPreview | null>(null);
  const [previewError, setPreviewError] = useState('');

  const load = (which: 'live' | 'demo') =>
    adminApi
      .get<DbStructure>(`/api/database?db=${which}`)
      .then((d) => {
        setData(d);
        setError('');
        setLocked(false);
      })
      .catch((e: Error) => {
        setData(null);
        setLocked(isLockedError(e));
        setError(isLockedError(e) ? '' : e.message);
      });

  useEffect(() => {
    void load(db);
  }, [db]);

  const tables = useMemo(() => data?.tables ?? [], [data]);
  const selectedKey = history[history.length - 1];
  const selected = tables.find((t) => tableKey(t) === selectedKey);
  const links = useMemo(() => (selected ? linksOf(tables, selected) : null), [tables, selected]);
  const shown = tables.filter((t) => matchesSearch(t, search));
  const schemas = [...new Set(shown.map((t) => t.schema))];

  const open = (key: string) => {
    setPreview(null);
    setPreviewError('');
    setHistory((h) => (h[h.length - 1] === key ? h : [...h, key]));
  };

  const switchDb = (which: 'live' | 'demo') => {
    setHistory([]);
    setPreview(null);
    setDb(which);
  };

  const loadPreview = async (t: DbTable) => {
    setPreviewError('');
    try {
      setPreview(
        await adminApi.get<DbPreview>(
          `/api/database/rows?db=${db}&schema=${encodeURIComponent(t.schema)}&table=${encodeURIComponent(t.name)}`
        )
      );
    } catch (e) {
      setPreviewError((e as Error).message);
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Database</h1>
          <p>
            The database as it is now, read from PostgreSQL itself. Read-only: no editing and no free-text SQL.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <div role="group" aria-label="Database" style={{ display: 'flex', gap: 8 }}>
            <button type="button" className={`btn ${db === 'live' ? 'btn-primary' : ''}`} aria-pressed={db === 'live'} onClick={() => switchDb('live')}>
              Live
            </button>
            <button
              type="button"
              className={`btn ${db === 'demo' ? 'btn-primary' : ''}`}
              aria-pressed={db === 'demo'}
              disabled={data !== null && !data.demoConfigured}
              title={data !== null && !data.demoConfigured ? 'No demo database is configured' : undefined}
              onClick={() => switchDb('demo')}
            >
              Demo
            </button>
          </div>
          <button type="button" className="btn" onClick={() => void load(db)}>
            <RefreshCw size={14} />
            <span>Refresh</span>
          </button>
        </div>
      </div>

      {locked && db === 'live' && <LockedNotice />}
      {error && <div className="banner banner-error" role="alert">{error}</div>}

      {data && (
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(240px, 320px) 1fr', gap: 16, alignItems: 'start' }}>
          <div className="card">
            <input
              type="text"
              aria-label="Search tables and columns"
              placeholder="Search tables and columns..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <p style={{ fontSize: 12, color: 'var(--muted)' }}>
              {shown.length} of {tables.length} tables
            </p>
            {schemas.map((schema) => (
              <div key={schema} style={{ marginBottom: 12 }}>
                <div style={{ display: 'flex', gap: 6, alignItems: 'center', marginBottom: 4 }}>
                  <strong className="mono">{schema}</strong>
                  <SchemaPill schema={schema} />
                </div>
                {shown
                  .filter((t) => t.schema === schema)
                  .map((t) => (
                    <button
                      key={tableKey(t)}
                      type="button"
                      className={`btn btn-sm ${tableKey(t) === selectedKey ? 'btn-primary' : ''}`}
                      style={{ display: 'flex', width: '100%', justifyContent: 'space-between', marginBottom: 2 }}
                      onClick={() => open(tableKey(t))}
                    >
                      <span className="mono">{t.name}</span>
                      <span className="tabular" style={{ color: 'var(--muted)' }}>
                        ~{t.approxRows.toLocaleString()}
                      </span>
                    </button>
                  ))}
              </div>
            ))}
          </div>

          <div>
            {!selected || !links ? (
              <div className="card">
                <p style={{ margin: 0 }}>Pick a table to see its columns, keys, indexes, grants and links.</p>
              </div>
            ) : (
              <>
                <div className="card" style={{ marginBottom: 16 }}>
                  <div className="card-header">
                    <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                      {history.length > 1 && (
                        <button type="button" className="btn btn-sm" onClick={() => setHistory((h) => h.slice(0, -1))}>
                          Back
                        </button>
                      )}
                      <h2 className="card-title mono">{tableKey(selected)}</h2>
                      <SchemaPill schema={selected.schema} />
                    </div>
                    <span style={{ fontSize: 12.5, color: 'var(--muted)' }} className="tabular">
                      ~{selected.approxRows.toLocaleString()} rows · {formatBytes(selected.bytes)} · owner {selected.owner}
                    </span>
                  </div>
                  {selected.comment && <p style={{ marginTop: 0 }}>{selected.comment}</p>}
                  <RelationshipView table={selected} incoming={links.incoming} outgoing={links.outgoing} onOpen={open} />
                </div>

                <div className="card" style={{ marginBottom: 16 }}>
                  <h3 className="card-title">Columns</h3>
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>Name</th>
                          <th>Type</th>
                          <th>Null</th>
                          <th>Default</th>
                          <th>Key</th>
                        </tr>
                      </thead>
                      <tbody>
                        {selected.columns.map((c) => {
                          const fk = selected.foreignKeys.find((f) => f.columns.includes(c.name));
                          return (
                            <tr key={c.name}>
                              <td className="mono">
                                {c.name} {c.hidden && <span className="pill pill-amber">hidden in preview</span>}
                              </td>
                              <td className="mono">{c.type}</td>
                              <td>{c.nullable ? 'yes' : 'no'}</td>
                              <td className="mono">{c.default ?? ''}</td>
                              <td>
                                {selected.primaryKey.includes(c.name) && <span className="pill pill-green">PK</span>}{' '}
                                {fk && (
                                  <button type="button" className="btn btn-sm" onClick={() => open(`${fk.refSchema}.${fk.refTable}`)}>
                                    → {fk.refSchema}.{fk.refTable}
                                  </button>
                                )}
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                </div>

                <div className="card" style={{ marginBottom: 16 }}>
                  <h3 className="card-title">Intended permissions</h3>
                  {data?.connectedAs && <p>Apps currently connect as: <span className="mono">{data.connectedAs.role}</span></p>}
                  {data?.connectedAs?.admin !== false && (
                    <div className="banner banner-warn" role="status" style={{ display: 'block' }}>
                      These are the permissions each app&apos;s role is meant to have. Today every app signs in as the database admin, so
                      they aren&apos;t enforced yet; see issue #37.
                    </div>
                  )}
                  {selected.grants.length === 0 ? (
                    <p>Only the owner ({selected.owner}).</p>
                  ) : (
                    <ul>
                      {selected.grants.map((g) => (
                        <li key={g.role}>
                          <span className="mono">{g.role}</span>: {g.privileges.join(', ')}
                        </li>
                      ))}
                    </ul>
                  )}
                  <h3 className="card-title">Indexes</h3>
                  <ul>
                    {selected.indexes.map((i) => (
                      <li key={i.name} className="mono" style={{ fontSize: 12 }}>
                        {i.definition}
                      </li>
                    ))}
                  </ul>
                </div>

                <div className="card">
                  <div className="card-header">
                    <h3 className="card-title">Preview rows</h3>
                    <button type="button" className="btn btn-sm" onClick={() => void loadPreview(selected)}>
                      Preview first 25 rows
                    </button>
                  </div>
                  <p style={{ marginTop: 0, fontSize: 12.5, color: 'var(--muted)' }}>
                    Read-only, at most 25 rows, and recorded in the audit log. Columns that look like secrets are never shown.
                  </p>
                  {previewError && <div className="banner banner-error" role="alert">{previewError}</div>}
                  {preview && preview.schema === selected.schema && preview.table === selected.name && (
                    <>
                      {preview.hiddenColumns.length > 0 && (
                        <p style={{ fontSize: 12.5 }}>Hidden: {preview.hiddenColumns.join(', ')}</p>
                      )}
                      <div className="table-wrap">
                        <table>
                          <thead>
                            <tr>
                              {preview.columns.map((c) => (
                                <th key={c}>{c}</th>
                              ))}
                            </tr>
                          </thead>
                          <tbody>
                            {preview.rows.length === 0 && (
                              <tr>
                                <td colSpan={preview.columns.length || 1}>No rows.</td>
                              </tr>
                            )}
                            {preview.rows.map((row, r) => (
                              <tr key={r}>
                                {row.map((v, i) => (
                                  <td key={i} className="mono" style={{ fontSize: 12 }}>
                                    {v ?? <span style={{ color: 'var(--muted)' }}>null</span>}
                                  </td>
                                ))}
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    </>
                  )}
                </div>
              </>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
