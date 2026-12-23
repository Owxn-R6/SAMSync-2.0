import { Link } from 'react-router-dom';
import { SortFilterHead } from '../../components/TableControls';
import type { TableControls } from '../../components/useTableControls';
import { ConsultancyProject } from '../../types';

/** The account's consultancy projects. */
export function AccountConsultancyTab({ table }: { table: TableControls<ConsultancyProject> }) {
  return (
    <div className="card">
      <div className="card-header">
        <h3>Consultancy Projects</h3>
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
                <td>{p.bookedDate}</td>
                <td>{p.chargeable ? 'Yes' : 'No'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
