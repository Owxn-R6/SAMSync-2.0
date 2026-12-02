import React, { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Download, Search } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const ReportingPage: React.FC = () => {
  const { can } = useRole();
  const { accounts, accountProducts, renewals } = useSamSyncData();
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const [expiredFilter, setExpiredFilter] = useState<'All' | 'Expired' | 'Active'>('All');

  const rows = useMemo(() => {
    return accounts.map((acc) => {
      const prods = accountProducts.filter((p) => p.accountId === acc.id);
      const ren = renewals.find((r) => r.accountId === acc.id);
      return {
        accountId: acc.id,
        accountName: acc.name,
        platform: acc.platform,
        productNames: prods.map((p) => p.productName).join(', ') || 'No Products',
        startDate: ren?.startDate ?? '—',
        endDate: ren?.endDate ?? acc.renewalDate ?? '—',
        billingSchedule: ren?.billingSchedule ?? acc.billingSchedule ?? '—',
        dealLength: ren?.dealLength ?? '—',
        licenseCount: ren?.licenseCount ?? acc.deviceCount,
        expired: ren?.expired ?? false,
      };
    });
  }, [accounts, accountProducts, renewals]);

  const filtered = rows
    .filter((r) => {
      const matchesText =
        r.accountName.toLowerCase().includes(search.toLowerCase()) ||
        r.productNames.toLowerCase().includes(search.toLowerCase());
      const matchesExpired =
        expiredFilter === 'All' ||
        (expiredFilter === 'Expired' && r.expired) ||
        (expiredFilter === 'Active' && !r.expired);
      return matchesText && matchesExpired;
    })
    .sort((a, b) => a.endDate.localeCompare(b.endDate));

  const exportCsv = () => {
    const header = 'Customer Name,Platform,Products,Start Date,End Date,Billing Schedule,Deal Length,License Count,Expired\n';
    const body = filtered
      .map(
        (r) =>
          `"${r.accountName}","${r.platform}","${r.productNames}","${r.startDate}","${r.endDate}","${r.billingSchedule}","${r.dealLength}",${r.licenseCount},${r.expired}`
      )
      .join('\n');
    const blob = new Blob([header + body], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'samsync-reports-overview.csv';
    a.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Reports Overview</h2>
          <p className="page-desc">
            Replaces Canvas App <code>oh_reporting_43462</code> using live joined Account, Product, and Renewal data.
          </p>
        </div>
        <button className="btn btn-primary" disabled={!can('reporting:export')} onClick={exportCsv}>
          <Download size={15} /> Export CSV
        </button>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={15} />
                <input
                  className="input"
                  placeholder="Filter by customer or product..."
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <select
                className="select"
                value={expiredFilter}
                onChange={(e) => setExpiredFilter(e.target.value as 'All' | 'Expired' | 'Active')}
              >
                <option value="All">Renewal Status: All</option>
                <option value="Active">Active</option>
                <option value="Expired">Expired</option>
              </select>
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Sorted by End Date ({filtered.length} rows)
            </span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Customer Name</th>
                  <th>Products</th>
                  <th>Start Date</th>
                  <th>End Date</th>
                  <th>Billing Schedule</th>
                  <th>Deal Length</th>
                  <th>License Count</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((r) => (
                  <tr
                    key={r.accountId}
                    className="clickable"
                    onClick={() => navigate(`/accounts/${r.accountId}`)}
                  >
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>{r.accountName}</td>
                    <td>{r.productNames}</td>
                    <td>{r.startDate}</td>
                    <td>{r.endDate}</td>
                    <td>{r.billingSchedule}</td>
                    <td>{r.dealLength}</td>
                    <td>{r.licenseCount.toLocaleString()}</td>
                    <td>
                      <span className={`badge ${r.expired ? 'badge-red' : 'badge-green'}`}>
                        {r.expired ? 'Expired' : 'Active'}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
};
