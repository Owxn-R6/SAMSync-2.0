import { Plus } from 'lucide-react';
import { Link } from 'react-router-dom';
import { SortFilterHead } from '../../components/TableControls';
import type { TableControls } from '../../components/useTableControls';
import { SamDocument } from '../../types';
import { formatDate } from '../../utils/localDate';

/** The account's healthchecks and buildsheets. */
export function AccountDocumentsTab({ table, newHref }: { table: TableControls<SamDocument>; newHref?: string }) {
  return (
    <div className="card">
      <div className="card-header">
        <h3>Healthchecks &amp; Buildsheets</h3>
        {newHref && (
          <Link className="btn btn-primary" to={newHref}>
            <Plus size={14} aria-hidden="true" /> New document
          </Link>
        )}
      </div>
      <div className="card-body">
        <table className="data-table">
          <SortFilterHead table={table} />
          <tbody>
            {table.rows.map((d) => (
              <tr key={d.id}>
                <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                  <Link to={`/documents/${d.id}`} className="table-link">
                    {d.documentName}
                  </Link>
                </td>
                <td>{d.format}</td>
                <td>{d.projectName}</td>
                <td>{d.consultant}</td>
                <td>
                  <span className={`badge ${d.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
                    {d.status}
                  </span>
                </td>
                <td>{formatDate(d.documentDate)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
