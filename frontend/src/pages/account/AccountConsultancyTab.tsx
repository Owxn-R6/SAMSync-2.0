import { Plus } from 'lucide-react';
import { Link } from 'react-router-dom';
import { SortFilterHead } from '../../components/TableControls';
import type { TableControls } from '../../components/useTableControls';
import { ConsultancyProject } from '../../types';
import { formatDate } from '../../utils/localDate';

/** The account's consultancy projects. */
export function AccountConsultancyTab({ table, newHref }: { table: TableControls<ConsultancyProject>; newHref?: string }) {
  return (
    <div className="card">
      <div className="card-header">
        <h3>Consultancy Projects</h3>
        {newHref && (
          <Link className="btn btn-primary" to={newHref}>
            <Plus size={14} aria-hidden="true" /> New project
          </Link>
        )}
      </div>
      <div className="card-body">
        <table className="data-table">
          <SortFilterHead table={table} />
          <tbody>
            {table.rows.map((p) => (
              <tr key={p.id}>
                <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                  <Link to={`/consultancy/${p.id}`} className="table-link">
                    {p.projectName}
                  </Link>
                </td>
                <td>{p.workType}</td>
                <td>{p.consultant}</td>
                <td>
                  <span className="badge badge-blue">{p.status}</span>
                </td>
                <td>{formatDate(p.bookedDate)}</td>
                <td>{p.chargeable ? 'Yes' : 'No'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
