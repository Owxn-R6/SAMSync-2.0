import { Link } from 'react-router-dom';
import { ClosedCasesRow } from '../../components/ClosedCasesRow';
import { SortFilterHead } from '../../components/TableControls';
import { VendorRef } from '../../components/VendorRef';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { accountCaseColumns, caseLastUpdated, caseNextAction, casePriorityTone } from '../../data/caseColumns';
import { formatTableDate } from '../../utils/tableControls';
import { useAccountCases } from './accountHooks';

/** All of the customer's cases; closed ones behind a row that shows them. */
export function AccountCasesTab({ cases: accountCases }: { cases: ReturnType<typeof useAccountCases> }) {
  const { cases } = useSamSyncData();
  const { myCases, shownCases, showClosed, setShowClosed, table } = accountCases;
  return (
    <div className="card">
      <div className="card-header">
        <h3>Cases</h3>
        {showClosed && myCases.some((c) => !c.isActive) && (
          <button type="button" className="btn" onClick={() => setShowClosed(false)}>
            Hide closed cases
          </button>
        )}
      </div>
      <div className="card-body">
        {myCases.length === 0 ? (
          <p className="page-desc">No cases for this customer yet.</p>
        ) : (
          <table className="data-table">
            <SortFilterHead table={table} />
            <tbody>
              {table.rows.map((c) => (
                <tr key={c.id}>
                  <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                    <Link to={`/cases/${c.id}`} className="table-link">
                      {c.caseNumber}
                    </Link>
                    {c.isVendorCase && (
                      <span className="badge badge-amber" style={{ marginLeft: 6 }} title="Vendor case">
                        Vendor
                      </span>
                    )}
                  </td>
                  <td>
                    <VendorRef supportCase={c} cases={cases} />
                  </td>
                  <td>{c.shortDescription}</td>
                  <td>{c.contactName}</td>
                  <td>{c.assignedUser}</td>
                  <td>{c.state}</td>
                  <td>
                    <span className={`badge badge-${casePriorityTone(c.priority)}`}>{c.priority}</span>
                  </td>
                  <td className="ai-next-action" title={caseNextAction(c)}>{caseNextAction(c)}</td>
                  <td>{formatTableDate(c.openedAt)}</td>
                  <td title={caseLastUpdated(c)}>{formatTableDate(caseLastUpdated(c))}</td>
                </tr>
              ))}
              <ClosedCasesRow
                count={showClosed ? 0 : myCases.length - shownCases.length}
                colSpan={accountCaseColumns.length}
                onShow={() => setShowClosed(true)}
              />
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
