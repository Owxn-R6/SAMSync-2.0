import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Search } from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { Combobox } from '../components/Combobox';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { goToList, showThem } from '../utils/drill';

// Issue #150: open ServiceNow cases past their response limit, from GET /api/reports/escalations (rules in Escalations.cs).

export interface EscalationRow {
  id: string;
  accountName: string;
  title: string;
  priority?: string | null;
  isHot: boolean;
  source: string;
  ownerName: string;
  lastResponse: string;
  journalRead: boolean;
  hoursQuiet: number;
  limitHours: number;
  /** Issue #547: the contract's SLA policy, when it set the limit. */
  slaPolicy?: string | null;
  link: string;
  state: string;
  acknowledgedBy?: string | null;
  acknowledgementNote?: string | null;
}

// A case's source is saved as SAMSync (rules match on it); people read the new name
const SHOWN_SOURCE: Record<string, string> = { SAMSync: 'Sync' };
const shownSource = (r: EscalationRow) => SHOWN_SOURCE[r.source] ?? r.source;

interface EscalationData {
  thresholds: { p1Hours: number; p2Hours: number; p3Hours: number; p4Hours: number };
  items: EscalationRow[];
}

const COLUMNS: TableColumn<EscalationRow>[] = [
  { key: 'owner', label: 'Owner', value: (r) => r.ownerName },
  { key: 'account', label: 'Customer', value: (r) => r.accountName },
  { key: 'item', label: 'Case', value: (r) => r.title },
  { key: 'priority', label: 'Priority', value: (r) => r.priority },
  { key: 'source', label: 'Source', value: shownSource, lowPriority: true },
  { key: 'lastResponse', label: 'Last reply from our team', value: (r) => r.lastResponse, type: 'date' },
  { key: 'quiet', label: 'Working hours quiet', value: (r) => r.hoursQuiet, type: 'number' },
  { key: 'state', label: 'State', value: (r) => r.state },
];

type StateFilter = 'All' | 'Pending' | 'Acknowledged' | 'Hot';

// The summary numbers and the table they open use this one rule
const inState = (r: EscalationRow, f: StateFilter) =>
  f === 'All' || (f === 'Hot' ? r.isHot : (r.state === 'Acknowledged') === (f === 'Acknowledged'));

const SUMMARY: [string, StateFilter, string][] = [
  ['Escalated cases', 'All', 'escalated cases'],
  ['Needs acknowledgement', 'Pending', 'cases needing acknowledgement'],
  ['Acknowledged', 'Acknowledged', 'acknowledged cases'],
  ['HOT customers', 'Hot', 'escalated cases from HOT customers'],
];

const AckForm: React.FC<{ row: EscalationRow; onDone: () => void; onCancel: () => void }> = ({ row, onDone, onCancel }) => {
  const { role } = useRole();
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError(null);
    try {
      await apiJson(`/reports/escalations/${encodeURIComponent(row.id)}/acknowledge`, role, { method: 'POST', body: { note } });
      onDone();
    } catch (err) {
      setError(err instanceof Error ? err.message : "The acknowledgement wasn't saved.");
      setSaving(false);
    }
  };
  return (
    <form className="report-ack-form" onSubmit={save}>
      <label htmlFor={`ack-${row.id}`}>Note for {row.title}</label>
      <textarea className="textarea" id={`ack-${row.id}`} required maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      {error && <p role="alert" style={{ color: 'var(--red-fg)', margin: 0 }}>{error}</p>}
      <div className="report-ack-actions">
        <button type="submit" className="btn btn-sm btn-primary" disabled={saving || !note.trim()}>Acknowledge</button>
        <button type="button" className="btn btn-sm" onClick={onCancel}>Cancel</button>
      </div>
    </form>
  );
};

const hours = (n: number) => (Math.round(n * 10) / 10).toString();

export const EscalationsReport: React.FC = () => {
  const { role } = useRole();
  const [data, setData] = useState<EscalationData | null>(null);
  const [failed, setFailed] = useState(false);
  const [acking, setAcking] = useState<string | null>(null);
  const [reloads, setReloads] = useState(0);
  const [search, setSearch] = useState('');
  const [stateFilter, setStateFilter] = useState<StateFilter>('All');
  const reconnects = useReconnectCount();
  useEffect(() => {
    let live = true;
    apiJson<EscalationData>('/reports/escalations', role)
      .then((r) => {
        if (!live) return;
        setData(r);
        setFailed(false);
      })
      .catch(() => live && setFailed(true));
    return () => {
      live = false;
    };
  }, [role, reconnects, reloads]);

  const items = useMemo(() => data?.items ?? [], [data]);
  const hasFilters = search.trim() !== '' || stateFilter !== 'All';
  const filtered = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return items.filter((r) => {
      const matchesText =
        needle === '' ||
        r.accountName.toLowerCase().includes(needle) ||
        r.title.toLowerCase().includes(needle) ||
        r.ownerName.toLowerCase().includes(needle);
      return matchesText && inState(r, stateFilter);
    });
  }, [items, search, stateFilter]);
  const table = useTableControls(filtered, COLUMNS, { key: 'owner', direction: 'asc' }, 'escalations');

  if (failed) return <p role="alert">Escalations can't be read here right now.</p>;
  if (!data) return <p>Loading escalations...</p>;
  const { p1Hours, p2Hours, p3Hours, p4Hours } = data.thresholds;

  return (
    <div>
      <section aria-label="Escalations summary">
        <div className="kpi-grid kpi-compact">
          {SUMMARY.map(([label, filter, what]) => {
            const n = items.filter((r) => inState(r, filter)).length;
            return (
              <button
                key={filter}
                type="button"
                className="kpi-card"
                aria-label={showThem(n, what)}
                onClick={() => {
                  setSearch('');
                  setStateFilter(filter);
                  table.restore({}, table.sort);
                  goToList('escalated-cases');
                }}
              >
                <div className="kpi-label">{label}</div>
                <div className="kpi-value">{n}</div>
              </button>
            );
          })}
        </div>
        <p className="report-note">
          Open ServiceNow cases with no comment or work note from our team within their working-hours limit (Mon–Fri, 09:00–17:30, excluding bank holidays): P1 {hours(p1Hours)}, P2 {hours(p2Hours)}, P3 {hours(p3Hours)}, P4 {hours(p4Hours)}. HOT customers get half. Team Leads are notified. Vendor cases are excluded.
        </p>
      </section>

      <section className="card report-filters" aria-label="Escalation filters">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Filter escalations by customer, case, or owner"
                  placeholder="Filter escalations"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <Combobox
                className="select"
                aria-label="Filter by escalation state"
                value={stateFilter}
                onChange={(e) => setStateFilter(e.target.value as StateFilter)}
              >
                <option value="All">State: All</option>
                <option value="Pending">Needs acknowledgement</option>
                <option value="Acknowledged">Acknowledged</option>
                <option value="Hot">HOT customers</option>
              </Combobox>
              <FiltersToggle table={table} />
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setStateFilter('All');
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
            <span className="report-meta" aria-live="polite">
              Showing {table.rows.length} of {items.length} escalations
            </span>
          </div>
        </div>
      </section>

      <section id="escalated-cases" tabIndex={-1} className="card" aria-label="Escalated cases">
        <div className="card-header">
          <h2>Escalated cases</h2>
          {items.some((r) => !r.journalRead) && (
            <span className="report-meta">* ServiceNow comments not read yet</span>
          )}
        </div>
        <div className="card-body">
          {items.length === 0 ? (
            <div className="empty-state">
              <p>No case is past its limit.</p>
            </div>
          ) : filtered.length === 0 ? (
            <div className="empty-state">
              <p>No escalations match your current filter.</p>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setStateFilter('All');
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <SortFilterHead table={table} />
                <tbody>
                  {table.rows.map((r) => (
                    <React.Fragment key={r.id}>
                      <tr>
                        <td className="cell-name">{r.ownerName}</td>
                        <td className="cell-name">{r.accountName}</td>
                        <td>
                          <Link className="table-link" to={r.link}>{r.title}</Link>
                        </td>
                        <td>
                          {r.priority ?? ''}
                          {r.isHot ? <> <span className="badge badge-red">(HOT)</span></> : null}
                        </td>
                        <td>{shownSource(r)}</td>
                        <td title={r.journalRead ? undefined : "ServiceNow's last update: the case's comments haven't been read yet"}>
                          {new Date(r.lastResponse).toLocaleString('en-GB', { dateStyle: 'short', timeStyle: 'short' })}{r.journalRead ? '' : '*'}
                        </td>
                        <td>{hours(r.hoursQuiet)} of {hours(r.limitHours)}{r.slaPolicy ? ` (${r.slaPolicy} SLA)` : ''}</td>
                        <td>
                          {r.state === 'Acknowledged' ? (
                            <span>
                              <span className="badge badge-green">Acknowledged</span> by {r.acknowledgedBy}: {r.acknowledgementNote}
                            </span>
                          ) : (
                            <>
                              <span className="badge badge-amber">{r.state}</span>{' '}
                              {acking !== r.id && (
                                <button type="button" className="btn btn-sm" onClick={() => setAcking(r.id)}>Acknowledge</button>
                              )}
                            </>
                          )}
                        </td>
                      </tr>
                      {acking === r.id && (
                        <tr>
                          <td colSpan={8}>
                            <AckForm row={r} onCancel={() => setAcking(null)} onDone={() => { setAcking(null); setReloads((n) => n + 1); }} />
                          </td>
                        </tr>
                      )}
                    </React.Fragment>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </section>
    </div>
  );
};
