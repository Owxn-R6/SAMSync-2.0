import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { RenewalForecastSummary } from '../types';
import { pounds } from '../utils/renewals';

/**
 * Issue #549: the renewals ending in the next 12 months weighted by ORBIT's band, from the API. Null until loaded, without
 * finance access (values are consultancy:finance data, and the API refuses others), or when the API can't be reached.
 * Loads again when the renewals change, so an edited value shows.
 */
export function useRenewalForecast(accountId?: string): RenewalForecastSummary | null {
  const { role, can } = useRole();
  const { renewals } = useSamSyncData();
  const allowed = can('consultancy:finance');
  const [forecast, setForecast] = useState<RenewalForecastSummary | null>(null);
  useEffect(() => {
    if (!allowed) return;
    let live = true;
    const query = accountId ? `?accountId=${encodeURIComponent(accountId)}` : '';
    fetchWithFallback<RenewalForecastSummary | null>(`/renewals/forecast${query}`, role, null)
      .then((res) => live && setForecast(res.data))
      .catch(() => live && setForecast(null)); // the rest of the page still works
    return () => {
      live = false;
    };
  }, [allowed, accountId, role, renewals]);
  return allowed ? forecast : null;
}

const BAND_BADGE: Record<string, string> = { green: 'badge-green', amber: 'badge-amber', red: 'badge-red', unknown: 'badge-gray' };

/** The forecast across every customer, for the Reporting page's Renewals tab. Shows nothing to roles without finance access. */
export function RenewalForecastCard() {
  const forecast = useRenewalForecast();
  if (!forecast) return null;
  const figures: [string, number, string][] = [
    ['Renewal value', forecast.value, 'Everything ending in the window'],
    ['Forecast', forecast.weighted, 'Value × the weight for ORBIT’s band'],
    ['Value at risk', forecast.atRisk, 'Value minus forecast'],
    ['Best case', forecast.best, 'Everything not lost renews'],
    ['Worst case', forecast.worst, 'Only renewed, or said staying'],
  ];
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h3>Renewal forecast: next {forecast.months} months</h3>
      </div>
      <div className="card-body">
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(160px, 1fr))', gap: 12, marginBottom: 8 }}>
          {figures.map(([label, value, sub]) => (
            <div key={label}>
              <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>{label}</div>
              <div style={{ fontSize: 20, fontWeight: 600 }}>{pounds(value)}</div>
              <div style={{ fontSize: 12, color: 'var(--muted)' }}>{sub}</div>
            </div>
          ))}
        </div>
        <p style={{ fontSize: 12.5, color: 'var(--muted)', margin: '0 0 8px' }}>
          {forecast.count} renewal{forecast.count === 1 ? '' : 's'}
          {forecast.withoutValue > 0 && `, ${forecast.withoutValue} with no value recorded (counted as £0)`}. Health bands are ORBIT’s; an
          admin sets the weights.
        </p>
        {forecast.rows.length > 0 && (
          <details>
            <summary style={{ cursor: 'pointer', fontSize: 12.5 }}>Each renewal, soonest decision first</summary>
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th scope="col">Customer</th>
                    <th scope="col">Decide by</th>
                    <th scope="col">Days</th>
                    <th scope="col">Value</th>
                    <th scope="col">ORBIT band</th>
                    <th scope="col">Weight</th>
                    <th scope="col">At risk</th>
                  </tr>
                </thead>
                <tbody>
                  {forecast.rows.map((r) => (
                    <tr key={r.renewalId}>
                      <td>
                        <Link to={`/accounts/${r.accountId}?tab=renewals`} className="table-link">
                          {r.accountName}
                        </Link>
                      </td>
                      <td>{r.decideBy}</td>
                      <td>{r.daysToDecide < 0 ? `${-r.daysToDecide} overdue` : r.daysToDecide}</td>
                      <td>{r.value === null ? 'Not recorded' : pounds(r.value)}</td>
                      <td>
                        <span className={`badge ${BAND_BADGE[r.band] ?? 'badge-gray'}`}>{r.band}</span>
                      </td>
                      <td>{r.basis === 'band' ? `${Math.round(r.weight * 100)}%` : r.basis === 'yes' ? '100% (renewing)' : '0% (leaving)'}</td>
                      <td>{pounds(r.atRisk)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </details>
        )}
      </div>
    </div>
  );
}
