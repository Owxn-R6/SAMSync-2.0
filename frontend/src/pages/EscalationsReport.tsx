import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';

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
    <form onSubmit={save}>
      <label htmlFor={`ack-${row.id}`}>Note for {row.title}</label>
      <textarea id={`ack-${row.id}`} required maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      {error && <p role="alert">{error}</p>}
      <button type="submit" className="btn btn-sm btn-primary" disabled={saving || !note.trim()}>Acknowledge</button>{' '}
      <button type="button" className="btn btn-sm" onClick={onCancel}>Cancel</button>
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
  const table = useTableControls(data?.items ?? [], COLUMNS, { key: 'owner', direction: 'asc' }, 'escalations');

  if (failed) return <p role="alert">Escalations can't be read here right now.</p>;
  if (!data) return <p>Loading escalations...</p>;
  const { p1Hours, p2Hours, p3Hours, p4Hours } = data.thresholds;

  return (
    <div className="card">
      <div className="card-body">
        <p className="page-desc">
          Open ServiceNow cases with no comment or work note from our team within their limit (a customer's own comment doesn't count), in working hours (Monday to Friday, 9:00 to
          17:30, not bank holidays): P1 {hours(p1Hours)}, P2 {hours(p2Hours)}, P3 {hours(p3Hours)}, P4 {hours(p4Hours)}. HOT customers' cases
          get half. The Leads of the owner's team are told. Vendor cases are not included.
        </p>
        <div className="toolbar">
          <FiltersToggle table={table} />
        </div>
        {data.items.length === 0 ? (
          <div className="empty-state">
            <p>No case is past its limit.</p>
          </div>
        ) : (
          <div className="table-wrap">
            <table className="data-table">
              <SortFilterHead table={table} />
              <tbody>
                {table.rows.map((r) => (
                  <React.Fragment key={r.id}>
                    <tr>
                      <td>{r.ownerName}</td>
                      <td>{r.accountName}</td>
                      <td>
                        <Link className="table-link" to={r.link}>{r.title}</Link>
                      </td>
                      <td>{r.priority ?? ''}{r.isHot ? ' (HOT)' : ''}</td>
                      <td>{shownSource(r)}</td>
                      <td title={r.journalRead ? undefined : "ServiceNow's last update: the case's comments haven't been read yet"}>
                        {new Date(r.lastResponse).toLocaleString('en-GB', { dateStyle: 'short', timeStyle: 'short' })}{r.journalRead ? '' : '*'}
                      </td>
                      <td>{hours(r.hoursQuiet)} of {hours(r.limitHours)}{r.slaPolicy ? ` (${r.slaPolicy} SLA)` : ''}</td>
                      <td>
                        {r.state === 'Acknowledged' ? (
                          <span>Acknowledged by {r.acknowledgedBy}: {r.acknowledgementNote}</span>
                        ) : (
                          <>
                            {r.state}{' '}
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
    </div>
  );
};
