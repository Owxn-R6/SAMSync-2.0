import { Link } from 'react-router-dom';
import { ClosedCasesRow } from '../../components/ClosedCasesRow';
import { MineToggle } from '../../components/MineToggle';
import { ProblemCount } from '../../components/ProblemBadges';
import { SortFilterHead } from '../../components/TableControls';
import { VendorRef } from '../../components/VendorRef';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { accountCaseColumns, caseLastUpdated, caseNextAction, casePriorityTone, caseRaisedVia } from '../../data/caseColumns';
import { formatTableDate } from '../../utils/tableControls';
import { useAccountCases } from './accountHooks';

/** All of the customer's cases; closed ones behind a row that shows them. */
export function AccountCasesTab({ cases: accountCases, accountId }: { cases: ReturnType<typeof useAccountCases>; accountId: string }) {
  const { cases } = useSamSyncData();
  const { myCases, listed, shownCases, showClosed, setShowClosed, showVendor, setShowVendor, vendorHidden, table } = accountCases;
  return (
    <div className="card">
      <div className="card-header">
        <h3>Cases</h3>
        <ProblemCount accountId={accountId} />
        {myCases.some((c) => c.isVendorCase) && (
          <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
            {vendorHidden > 0 && (
              <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                {vendorHidden} vendor case{vendorHidden === 1 ? '' : 's'} hidden
              </span>
            )}
            <MineToggle id="account-show-vendor-cases" label="Show vendor cases" checked={showVendor} onChange={setShowVendor} />
          </div>
        )}
        {showClosed && listed.some((c) => !c.isActive) && (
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
                  <td>{caseRaisedVia(c)}</td>
                  <td className="ai-next-action" title={caseNextAction(c)}>{caseNextAction(c)}</td>
                  <td>{formatTableDate(c.openedAt)}</td>
                  <td title={caseLastUpdated(c)}>{formatTableDate(caseLastUpdated(c))}</td>
                </tr>
              ))}
              <ClosedCasesRow
                count={showClosed ? 0 : listed.length - shownCases.length}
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
