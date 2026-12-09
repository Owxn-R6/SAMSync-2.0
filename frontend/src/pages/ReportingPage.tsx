import React, { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { ArrowUpDown, BarChart3, Download, Search } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';

type SortKey = 'accountName' | 'endDate' | 'licenseCount';

function escapeCsvCell(value: string | number | boolean): string {
  return `"${String(value).replace(/"/g, '""')}"`;
}

export const ReportingPage: React.FC = () => {
  const { can } = useRole();
  const { accounts, accountProducts, renewals } = useSamSyncData();
  const { showToast } = useToast();

  const [search, setSearch] = useState('');
  const [expiredFilter, setExpiredFilter] = useState<'All' | 'Expired' | 'Active'>('All');
  const [sortKey, setSortKey] = useState<SortKey>('endDate');
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('asc');

  const rows = useMemo(() => {
    return accounts.map((acc) => {
      const prods = accountProducts.filter((p) => p.accountId === acc.id);
      const accRenewals = renewals
        .filter((r) => r.accountId === acc.id)
        .sort((a, b) => a.endDate.localeCompare(b.endDate));
      const primaryRen = accRenewals[0];
      return {
        accountId: acc.id,
        accountName: acc.name,
        platform: acc.platform,
        productNames: prods.map((p) => p.productName).join(', ') || 'No Products',
        startDate: primaryRen?.startDate ?? '—',
        endDate: primaryRen?.endDate ?? acc.renewalDate ?? '—',
        billingSchedule: primaryRen?.billingSchedule ?? acc.billingSchedule ?? '—',
        dealLength: primaryRen?.dealLength ?? '—',
        licenseCount:
          accRenewals.length > 0
            ? accRenewals.reduce((sum, r) => sum + r.licenseCount, 0)
            : acc.deviceCount,
        renewalCount: accRenewals.length,
        expired: accRenewals.some((r) => r.expired),
      };
    });
  }, [accounts, accountProducts, renewals]);

  const hasFilters = search.trim() !== '' || expiredFilter !== 'All';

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
    .sort((a, b) => {
      if (sortKey === 'licenseCount') {
        return sortDir === 'asc'
          ? a.licenseCount - b.licenseCount
          : b.licenseCount - a.licenseCount;
      }
      const valA = a[sortKey].toLowerCase();
      const valB = b[sortKey].toLowerCase();
      return sortDir === 'asc' ? valA.localeCompare(valB) : valB.localeCompare(valA);
    });

  const toggleSort = (key: SortKey) => {
    if (sortKey === key) {
      setSortDir((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      setSortKey(key);
      setSortDir('asc');
    }
  };

  const exportCsv = () => {
    const header =
      'Customer Name,Platform,Products,Start Date,End Date,Billing Schedule,Deal Length,License Count,Expired\n';
    const body = filtered
      .map((r) =>
        [
          escapeCsvCell(r.accountName),
          escapeCsvCell(r.platform),
          escapeCsvCell(r.productNames),
          escapeCsvCell(r.startDate),
          escapeCsvCell(r.endDate),
          escapeCsvCell(r.billingSchedule),
          escapeCsvCell(r.dealLength),
          r.licenseCount,
          r.expired,
        ].join(',')
      )
      .join('\n');
    const blob = new Blob([header + body], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'samsync-reports-overview.csv';
    a.click();
    URL.revokeObjectURL(url);
    showToast(`Exported ${filtered.length} report rows to CSV`);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Reports Overview</h1>
          <p className="page-desc">
            Joined Customer, Product, and Renewal exposure view across all managed accounts.
          </p>
        </div>
        <button
          type="button"
          className="btn btn-primary"
          disabled={!can('reporting:export') || filtered.length === 0}
          onClick={exportCsv}
        >
          <Download size={15} aria-hidden="true" /> Export CSV
        </button>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Filter report by customer or product"
                  placeholder="Filter reports"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <select
                className="select"
                aria-label="Filter by renewal status"
                value={expiredFilter}
                onChange={(e) => setExpiredFilter(e.target.value as 'All' | 'Expired' | 'Active')}
              >
                <option value="All">Renewal Status: All</option>
                <option value="Active">Active</option>
                <option value="Expired">Expired</option>
              </select>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setExpiredFilter('All');
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {filtered.length} of {rows.length} accounts
            </span>
          </div>

          {filtered.length === 0 ? (
            <div className="empty-state">
              <BarChart3 size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>No report rows match your current filter.</p>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setExpiredFilter('All');
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th aria-sort={sortKey === 'accountName' ? (sortDir === 'asc' ? 'ascending' : 'descending') : 'none'}>
                      <button type="button" className="sort-btn" onClick={() => toggleSort('accountName')}>
                        Customer Name <ArrowUpDown size={12} aria-hidden="true" />
                      </button>
                    </th>
                    <th>Products</th>
                    <th>Start Date</th>
                    <th aria-sort={sortKey === 'endDate' ? (sortDir === 'asc' ? 'ascending' : 'descending') : 'none'}>
                      <button type="button" className="sort-btn" onClick={() => toggleSort('endDate')}>
                        End Date <ArrowUpDown size={12} aria-hidden="true" />
                      </button>
                    </th>
                    <th>Billing Schedule</th>
                    <th>Deal Length</th>
                    <th aria-sort={sortKey === 'licenseCount' ? (sortDir === 'asc' ? 'ascending' : 'descending') : 'none'}>
                      <button type="button" className="sort-btn" onClick={() => toggleSort('licenseCount')}>
                        License Count <ArrowUpDown size={12} aria-hidden="true" />
                      </button>
                    </th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {filtered.map((r) => (
                    <tr key={r.accountId}>
                      <td>
                        <Link to={`/accounts/${r.accountId}`} className="table-link">
                          {r.accountName}
                        </Link>
                        {r.renewalCount > 1 && (
                          <span className="badge badge-blue" style={{ marginLeft: 8 }}>
                            {r.renewalCount} renewals
                          </span>
                        )}
                      </td>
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
          )}
        </div>
      </div>
    </div>
  );
};
