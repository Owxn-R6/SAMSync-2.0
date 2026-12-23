import { Link } from 'react-router-dom';
import { SortFilterHead } from '../../components/TableControls';
import type { TableControls } from '../../components/useTableControls';
import { SamDocument } from '../../types';

/** The account's healthchecks and buildsheets. */
export function AccountDocumentsTab({ table }: { table: TableControls<SamDocument> }) {
  return (
    <div className="card">
      <div className="card-header">
        <h3>Healthchecks &amp; Buildsheets</h3>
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
                <td>{d.documentDate}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
