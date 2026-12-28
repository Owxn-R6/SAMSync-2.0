import { Link } from 'react-router-dom';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { accountAncestors, accountDescendants, renewalsDue, RENEWAL_WINDOW_DAYS } from '../data/accountHierarchy';
import { openCaseCounts } from '../data/openCaseCounts';

/**
 * Issue #556: where the account sits in its group. The path from the top, its child accounts, and for a parent the group's
 * open cases and renewals due (this account and everything below it). Nothing shows for an account outside any group.
 */
export function AccountGroupCard({ accountId }: { accountId: string }) {
  const { accounts, cases: allCases, renewals } = useSamSyncData();
  const above = accountAncestors(accounts, accountId);
  const below = accountDescendants(accounts, accountId);
  if (above.length === 0 && below.length === 0) return null;

  const children = below.filter((a) => a.parentAccountId === accountId);
  const open = openCaseCounts(allCases);
  // Each figure counts the account and everything below it
  const subtree = (id: string) => [id, ...accountDescendants(accounts, id).map((a) => a.id)];
  const cases = (id: string) => subtree(id).reduce((n, x) => n + (open.get(x) ?? 0), 0);
  const due = (id: string) => renewalsDue(renewals, subtree(id));

  return (
    <div className="card">
      <div className="card-header">
        <h3>Customer group</h3>
      </div>
      <div className="card-body">
        {above.length > 0 && (
          <nav aria-label="Parent customers" style={{ fontSize: 13, marginBottom: 10 }}>
            {above.map((a) => (
              <span key={a.id}>
                <Link to={`/accounts/${a.id}`}>{a.name}</Link> ›{' '}
              </span>
            ))}
            <strong>{accounts.find((a) => a.id === accountId)?.name}</strong>
          </nav>
        )}
        {below.length > 0 && (
          <>
            <p style={{ fontSize: 13, margin: '0 0 8px' }}>
              Group total: {below.length} customer{below.length === 1 ? '' : 's'} below this one, {cases(accountId)} open
              cases, {due(accountId)} renewals due in the next {RENEWAL_WINDOW_DAYS} days.
            </p>
            <table className="data-table">
              <thead>
                <tr>
                  <th>Child customer</th>
                  <th>Open cases</th>
                  <th>Renewals due</th>
                </tr>
              </thead>
              <tbody>
                {children.map((a) => (
                  <tr key={a.id}>
                    <td>
                      <Link to={`/accounts/${a.id}`}>{a.name}</Link>
                    </td>
                    <td>{cases(a.id)}</td>
                    <td>{due(a.id)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        )}
      </div>
    </div>
  );
}
