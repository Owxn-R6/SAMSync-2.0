import React, { useMemo, useState } from 'react';
import { Download, Search } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { mockAccountProducts, mockAccounts, mockRenewals } from '../data/mockData';

export const ReportingPage: React.FC = () => {
  const { can } = useRole();
  const [search, setSearch] = useState('');
  const [expiredFilter, setExpiredFilter] = useState<'All' | 'Expired' | 'Active'>('All');

  // Replaces client-side ForAll/LookUp full-outer join in oh_reporting_43462
  const rows = useMemo(() => {
    return mockAccounts.map((acc) => {
      const products = mockAccountProducts.filter((p) => p.accountId === acc.id);
      const renewal = mockRenewals.find((r) => r.accountId === acc.id);
      return {
        accountId: acc.id,
        accountName: acc.name,
        platform: acc.platform,
        productNames: products.map((p) => p.productName).join(', ') || 'No Products',
        productCount: products.length,
        endDate: renewal?.endDate ?? acc.renewalDate ?? '—',
        licenseCount: renewal?.licenseCount ?? acc.deviceCount,
        dealLength: renewal?.dealLength ?? '—',
        expired: renewal?.expired ?? false,
      };
    });
  }, []);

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
    const header = 'Account,Platform,Products,Deal Length,End Date,Licenses,Expired\n';
    const body = filtered
      .map(
        (r) =>
          `"${r.accountName}","${r.platform}","${r.productNames}","${r.dealLength}","${r.endDate}",${r.licenseCount},${r.expired}`
      )
      .join('\n');
    const blob = new Blob([header + body], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'samsync-renewals-report.csv';
    a.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Reporting (Accounts, Products &amp; Renewals)</h2>
          <p className="page-desc">
            Replaces Canvas App <code>oh_reporting_43462</code> (which had to run in-memory <code>ForAll</code>/<code>LookUp</code> joins due to Power Apps delegation limits).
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
                  placeholder="Filter by account or product..."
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
              Sorted by Renewal End Date ({filtered.length} rows)
            </span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Account</th>
                  <th>Platform</th>
                  <th>Products</th>
                  <th>Deal Length</th>
                  <th>End Date</th>
                  <th>Licenses / Devices</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((r) => (
                  <tr key={r.accountId}>
                    <td style={{ fontWeight: 600, color: 'var(--navy)' }}>{r.accountName}</td>
                    <td>{r.platform}</td>
                    <td>{r.productNames}</td>
                    <td>{r.dealLength}</td>
                    <td>{r.endDate}</td>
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
