import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';

// Issue #150: quiet cases and HOT customers from GET /api/reports/escalations (rules in Escalations.cs).

export interface EscalationRow {
  kind: string;
  id: string;
  accountName: string;
  title: string;
  priority?: string | null;
  source: string;
  ownerName: string;
  lastUpdate: string;
  idleDays: number;
  link: string;
  state: string;
}

// A HOT customer's source is saved as SAMSync (rules match on it); people read the new name
const SHOWN_SOURCE: Record<string, string> = { SAMSync: 'Sync' };
const shownSource = (r: EscalationRow) => SHOWN_SOURCE[r.source] ?? r.source;

interface EscalationData {
  thresholds: { caseStaleDays: number; hotNoteDays: number; escalateAfterDays: number };
  items: EscalationRow[];
}

const COLUMNS: TableColumn<EscalationRow>[] = [
  { key: 'owner', label: 'Owner', value: (r) => r.ownerName },
  { key: 'account', label: 'Customer', value: (r) => r.accountName },
  { key: 'item', label: 'Item', value: (r) => r.title },
  { key: 'priority', label: 'Priority', value: (r) => r.priority },
  { key: 'source', label: 'Source', value: shownSource, lowPriority: true },
  { key: 'lastUpdate', label: 'Last update', value: (r) => r.lastUpdate, type: 'date' },
  { key: 'idle', label: 'Days quiet', value: (r) => r.idleDays, type: 'number' },
  { key: 'state', label: 'State', value: (r) => r.state },
];

export const EscalationsReport: React.FC = () => {
  const { role } = useRole();
  const [data, setData] = useState<EscalationData | null>(null);
  const [failed, setFailed] = useState(false);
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
  }, [role, reconnects]);
  const table = useTableControls(data?.items ?? [], COLUMNS, { key: 'owner', direction: 'asc' }, 'escalations');

  if (failed) return <p role="alert">Escalations can't be read here right now.</p>;
  if (!data) return <p>Loading escalations...</p>;
  const { caseStaleDays, hotNoteDays, escalateAfterDays } = data.thresholds;

  return (
    <div className="card">
      <div className="card-body">
        <p className="page-desc">
          Open cases with no update for {caseStaleDays} days and HOT customers with no note for {hotNoteDays} days. The owner is told
          first, then the Leads {escalateAfterDays} days later. Vendor cases are not included.
        </p>
        <div className="toolbar">
          <FiltersToggle table={table} />
        </div>
        {data.items.length === 0 ? (
          <div className="empty-state">
            <p>Nothing has gone quiet.</p>
          </div>
        ) : (
          <div className="table-wrap">
            <table className="data-table">
              <SortFilterHead table={table} />
              <tbody>
                {table.rows.map((r) => (
                  <tr key={`${r.kind}-${r.id}`}>
                    <td>{r.ownerName}</td>
                    <td>{r.accountName}</td>
                    <td>
                      <Link className="table-link" to={r.link}>{r.title}</Link>
                    </td>
                    <td>{r.priority ?? ''}</td>
                    <td>{shownSource(r)}</td>
                    <td>{new Date(r.lastUpdate).toLocaleDateString('en-GB')}</td>
                    <td>{r.idleDays}</td>
                    <td>{r.state}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};
