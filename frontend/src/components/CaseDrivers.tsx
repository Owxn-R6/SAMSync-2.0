import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { fetchWithFallback } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { showThem } from '../utils/drill';
import { RecordsButton } from './DrillThrough';

// Case trend analysis (issue #682): what is driving this month's cases. Worked out by the API (CaseAnalytics.cs).

export interface CaseDriver {
  kind: 'Category' | 'Product' | 'Customer';
  id: string;
  name: string;
  thisMonth: number;
  average: number;
  spike: boolean;
  cases: { id: string; caseNumber: string; accountName: string; shortDescription: string }[];
}
export interface CaseDriverSummary {
  month: string;
  thisMonth: number;
  average: number;
  spike: boolean;
  spikePercent: number;
  spikeMinCases: number;
  rows: CaseDriver[];
}

const usual = (n: number) => n.toLocaleString('en-GB', { maximumFractionDigits: 1 });
const SpikeBadge = () => <span className="badge badge-red">Spike</span>;

/** The month's total, then each driver with its cases. `customers` off on one customer's page, where that row says nothing new. */
export const CaseDriversTable: React.FC<{ drivers: CaseDriverSummary; customers?: boolean }> = ({ drivers, customers = true }) => {
  const rows = drivers.rows.filter((r) => customers || r.kind !== 'Customer');
  return (
    <>
      <p>
        {drivers.thisMonth} {drivers.thisMonth === 1 ? 'case' : 'cases'} so far in {new Date(`${drivers.month}-01T00:00:00`).toLocaleDateString('en-GB', { month: 'long', year: 'numeric' })}, against {usual(drivers.average)} a month over the 90 days before. {drivers.spike && <SpikeBadge />}
      </p>
      <p className="page-desc">
        A spike is at least {drivers.spikeMinCases} cases and {drivers.spikePercent}% of the usual month. Product is known only for cases linked to a problem.
      </p>
      {rows.length === 0 ? (
        <p className="orbit-empty">Nothing has changed against the usual month.</p>
      ) : (
        <div className="table-wrap" role="region" aria-label="Case drivers table" tabIndex={0}>
          <table className="data-table">
            <thead>
              <tr>
                <th scope="col">Driver</th>
                <th scope="col" className="num">This month</th>
                <th scope="col" className="num">Usual month</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={`${r.kind}-${r.id}`}>
                  <td className="cell-name">
                    <span className="page-desc">{r.kind}: </span>
                    {r.kind === 'Customer' ? <Link className="table-link" to={`/accounts/${r.id}`}>{r.name}</Link> : r.name} {r.spike && <SpikeBadge />}
                  </td>
                  <td className="num">
                    <RecordsButton
                      what={`cases this month for ${r.name}`}
                      count={r.thisMonth}
                      label={showThem(r.thisMonth, `cases this month for ${r.name}`)}
                      records={() => r.cases.map((c) => ({ id: c.id, label: `${c.caseNumber}, ${c.accountName}: ${c.shortDescription}`, to: `/cases/${c.id}` }))}
                    >
                      {r.thisMonth}
                    </RecordsButton>
                  </td>
                  <td className="num">{usual(r.average)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
};

/** The customer page's card: the same figures as the report, for one customer. Key it by customer. */
export const CaseDriversCard: React.FC<{ accountId: string }> = ({ accountId }) => {
  const { role } = useRole(); // every role reads cases
  // undefined while loading, null when the figures can't be read
  const [drivers, setDrivers] = useState<CaseDriverSummary | null>();
  const reconnects = useReconnectCount();
  useEffect(() => {
    let live = true;
    fetchWithFallback<{ drivers?: CaseDriverSummary } | null>(`/reports/case-analytics?accountId=${encodeURIComponent(accountId)}`, role, null)
      .then((res) => live && setDrivers(res.data?.drivers ?? null))
      .catch(() => live && setDrivers(null));
    return () => {
      live = false;
    };
  }, [accountId, role, reconnects]);

  return (
    <section className="card" aria-label="Case drivers">
      <div className="card-header">
        <h3>Case drivers</h3>
      </div>
      <div className="card-body">
        {drivers ? (
          <CaseDriversTable drivers={drivers} customers={false} />
        ) : (
          <p className="orbit-empty">{drivers === null ? "Case drivers can't be read right now." : 'Working out the figures…'}</p>
        )}
      </div>
    </section>
  );
};
