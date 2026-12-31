import React, { useMemo, useState } from 'react';
import { Link, useLocation, useSearchParams } from 'react-router-dom';
import { useOnChange } from '../components/useOnChange';
import { BarChart3, Download, Search } from 'lucide-react';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { EscalationsReport } from './EscalationsReport';
import { useTableControls } from '../components/useTableControls';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { formatTableDate, TableColumn } from '../utils/tableControls';
import { MineToggle } from '../components/MineToggle';
import { SavedViews } from '../components/SavedViews';
import { escapeCsvCell } from '../utils/csv';
import { daysUntil, primaryRenewal } from '../utils/renewals';
import { CaseAnalyticsReport } from './CaseAnalyticsReport';
import { localDate } from '../utils/localDate';
import { Combobox } from '../components/Combobox';
import { goToList, showSuffix } from '../utils/drill';
import { RenewalForecastCard } from '../components/RenewalForecast';
import { SavingsSummaryCard } from '../components/SavingsLedger';
import { VendorAuditsPortfolioCard } from '../components/VendorAudits';
import { DashboardWidgetGrid } from '../components/charts/DashboardWidgetGrid';
import type { VisualWidgetConfig } from '../components/charts/chartTypes';
import { useOptionalPageOverride } from '../context/PageContentContext';
import { ReportDesigner } from './ReportDesigner';
import { QuarterlyReport } from './QuarterlyReport';

const RENEWAL_VISUALS: VisualWidgetConfig[] = [
  {
    id: 'reporting-ren-status',
    title: 'Renewals by Time Horizon',
    subtitle: 'Click a slice to cross-filter',
    visualType: 'donut',
    dataset: 'renewals',
    groupBy: 'statusBucket',
    aggregation: 'count',
    span: 6,
    palette: 'rag',
    showLegend: true,
  },
  {
    id: 'reporting-ren-platform',
    title: 'Licences by Platform',
    subtitle: 'Total renewal licence counts',
    visualType: 'horizontal-bar',
    dataset: 'renewals',
    groupBy: 'platform',
    valueField: 'licenseCount',
    aggregation: 'sum',
    span: 6,
    palette: 'brand',
    showValues: true,
  },
];

interface ReportRow {
  accountId: string;
  accountName: string;
  platform: string;
  productNames: string;
  startDate: string;
  endDate: string;
  billingSchedule: string;
  dealLength: string;
  licenseCount: number;
  daysLeft: number | null;
  renewalCount: number;
  expired: boolean;
}

type RenewalFilter = 'All' | 'Expired' | 'Active' | 'DueSoon';

// The summary numbers and the table they open use this one rule
const inRenewalFilter = (r: ReportRow, f: RenewalFilter) =>
  f === 'All' ||
  (f === 'Expired' ? r.expired : !r.expired && (f === 'Active' || (r.daysLeft !== null && r.daysLeft <= 90)));

const SUMMARY: [string, RenewalFilter][] = [
  ['Customers', 'All'],
  ['Active', 'Active'],
  ['Due ≤90 days', 'DueSoon'],
  ['Expired', 'Expired'],
];

const COLUMNS: TableColumn<ReportRow>[] = [
  { key: 'accountName', label: 'Customer Name', value: (r) => r.accountName },
  { key: 'productNames', label: 'Products', value: (r) => r.productNames },
  { key: 'startDate', label: 'Start Date', value: (r) => (r.startDate === '—' ? null : r.startDate), type: 'date' },
  { key: 'endDate', label: 'End Date', value: (r) => (r.endDate === '—' ? null : r.endDate), type: 'date' },
  { key: 'daysLeft', label: 'Days Left', value: (r) => r.daysLeft, type: 'number' },
  { key: 'billingSchedule', label: 'Billing Schedule', value: (r) => r.billingSchedule },
  { key: 'dealLength', label: 'Deal Length', value: (r) => r.dealLength },
  { key: 'licenseCount', label: 'License Count', value: (r) => r.licenseCount, type: 'number' },
  { key: 'status', label: 'Status', value: (r) => (r.expired ? 'Expired' : 'Active') },
];

export const ReportingPage: React.FC = () => {
  const { can } = useRole();
  const { accounts, accountProducts, renewals: allRenewals, cases, projects, tasks, servers } = useSamSyncData();
  const { showToast } = useToast();
  const reportingOverride = useOptionalPageOverride('/reporting');
  const hideDefaultVisuals = useMemo(() => {
    if (!reportingOverride?.layoutJson) return false;
    try {
      const parsed = JSON.parse(reportingOverride.layoutJson) as { hiddenSections?: string[] };
      return Array.isArray(parsed.hiddenSections) && parsed.hiddenSections.includes('visuals');
    } catch {
      return false;
    }
  }, [reportingOverride?.layoutJson]);

  const [params, setParams] = useSearchParams();
  const wanted = params.get('tab');
  const linkedTab =
    wanted === 'escalations' && can('escalations:read')
      ? 'escalations'
      : (wanted === 'quarterly' && can('reporting:quarterly')) || wanted === 'renewals' || wanted === 'designer' || wanted === 'cases'
        ? wanted
        : null;
  const [tab, setTab] = useState<'quarterly' | 'renewals' | 'cases' | 'escalations' | 'designer'>(
    (linkedTab as 'quarterly' | null) ?? (can('reporting:quarterly') ? 'quarterly' : 'renewals')
  );
  // Ctrl+K can pick another tab while Reporting is already open. A link with no tab leaves the page as it is
  useOnChange(useLocation().key, () => {
    if (linkedTab) setTab(linkedTab as typeof tab);
  });
  const [search, setSearch] = useState('');
  const [expiredFilter, setExpiredFilter] = useState<RenewalFilter>('All');
  const [withLicences, setWithLicences] = useState(false);
  // Customers who have left have nothing to renew
  const current = useMemo(() => accounts.filter((a) => !a.isRetired), [accounts]);
  const renewals = useMemo(() => {
    const ids = new Set(current.map((a) => a.id));
    return allRenewals.filter((r) => ids.has(r.accountId) && (withLicences || !r.fromConnector));
  }, [allRenewals, current, withLicences]);

  const rows = useMemo((): ReportRow[] => {
    const today = localDate();
    return current.map((acc) => {
      const prods = accountProducts.filter((p) => p.accountId === acc.id);
      const accRenewals = renewals.filter((r) => r.accountId === acc.id);
      const primaryRen = primaryRenewal(accRenewals, today);
      const endDate = primaryRen?.endDate ?? acc.renewalDate ?? '—';
      return {
        accountId: acc.id,
        accountName: acc.name,
        platform: acc.platform,
        productNames: prods.map((p) => p.productName).join(', ') || 'No Products',
        startDate: primaryRen?.startDate ?? '—',
        endDate,
        daysLeft: daysUntil(endDate, today),
        billingSchedule: primaryRen?.billingSchedule ?? acc.billingSchedule ?? '—',
        dealLength: primaryRen?.dealLength ?? '—',
        licenseCount:
          accRenewals.length > 0
            ? accRenewals.reduce((sum, r) => sum + r.licenseCount, 0)
            : acc.deviceCount ?? 0,
        renewalCount: accRenewals.length,
        expired: accRenewals.some((r) => r.expired),
      };
    });
  }, [current, accountProducts, renewals]);

  const hasFilters = search.trim() !== '' || expiredFilter !== 'All';

  const filtered = rows
    .filter((r) => {
      const matchesText =
        r.accountName.toLowerCase().includes(search.toLowerCase()) ||
        r.productNames.toLowerCase().includes(search.toLowerCase());
      return matchesText && inRenewalFilter(r, expiredFilter);
    });
  const table = useTableControls(filtered, COLUMNS, { key: 'endDate', direction: 'asc' }, 'reporting');

  const exportCsv = () => {
    const header =
      'Customer Name,Platform,Products,Start Date,End Date,Days Left,Billing Schedule,Deal Length,License Count,Expired\n';
    const body = table.rows
      .map((r) =>
        [
          escapeCsvCell(r.accountName),
          escapeCsvCell(r.platform),
          escapeCsvCell(r.productNames),
          escapeCsvCell(r.startDate),
          escapeCsvCell(r.endDate),
          r.daysLeft ?? '',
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
    showToast(`Exported ${table.rows.length} report rows to CSV`);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Reporting</h1>
          <p className="page-desc">
            {can('reporting:quarterly') ? 'The quarter at a glance, renewal' : 'Renewal'} exposure, case analytics, escalation tracking, and custom report designer.
          </p>
        </div>
        {tab === 'renewals' && (
          <button
            type="button"
            className="btn btn-primary"
            disabled={!can('reporting:export') || table.rows.length === 0}
            onClick={exportCsv}
          >
            <Download size={15} aria-hidden="true" /> Export CSV
          </button>
        )}
      </div>

      <div className="tabs" role="tablist" aria-label="Reporting views">
        {can('reporting:quarterly') && (
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'quarterly'}
            className={`tab-btn ${tab === 'quarterly' ? 'active' : ''}`}
            onClick={() => {
              setTab('quarterly');
              if (params.has('section')) setParams({ tab: 'quarterly' });
            }}
          >
            Quarterly
          </button>
        )}
        <button type="button" role="tab" aria-selected={tab === 'renewals'} className={`tab-btn ${tab === 'renewals' ? 'active' : ''}`} onClick={() => setTab('renewals')}>
          Renewals
        </button>
        <button type="button" role="tab" aria-selected={tab === 'cases'} className={`tab-btn ${tab === 'cases' ? 'active' : ''}`} onClick={() => setTab('cases')}>
          Case analytics
        </button>
        {can('escalations:read') && (
          <button type="button" role="tab" aria-selected={tab === 'escalations'} className={`tab-btn ${tab === 'escalations' ? 'active' : ''}`} onClick={() => setTab('escalations')}>
            Escalations
          </button>
        )}
        <button type="button" role="tab" aria-selected={tab === 'designer'} className={`tab-btn ${tab === 'designer' ? 'active' : ''}`} onClick={() => setTab('designer')}>
          Report Designer
        </button>
      </div>

      {tab === 'quarterly' && can('reporting:quarterly') ? (
        <QuarterlyReport />
      ) : tab === 'designer' ? (
        <ReportDesigner />
      ) : tab === 'escalations' ? (
        <EscalationsReport />
      ) : tab === 'cases' ? (
        <CaseAnalyticsReport />
      ) : (
        <>
          <section aria-label="Renewal summary">
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12, marginBottom: 12, fontSize: 13 }}>
              <MineToggle id="with-licences" label="Include customers' own licences" checked={withLicences} onChange={setWithLicences} />
              <span style={{ color: 'var(--muted)' }}>Read from tools such as Snow Atlas. The forecast is always our contracts only.</span>
            </div>
            <div className="kpi-grid kpi-compact">
              {SUMMARY.map(([label, filter]) => {
                const n = rows.filter((r) => inRenewalFilter(r, filter)).length;
                return (
                  <button
                    key={filter}
                    type="button"
                    className="kpi-card"
                    onClick={() => {
                      setSearch('');
                      setExpiredFilter(filter);
                      table.restore({}, table.sort);
                      goToList('renewal-details');
                    }}
                  >
                    <div className="kpi-label">{label}</div>
                    <div className="kpi-value">{n}</div>
                    <span className="sr-only">{showSuffix(n)}</span>
                  </button>
                );
              })}
            </div>
            {!hideDefaultVisuals && (
              <DashboardWidgetGrid
                widgets={RENEWAL_VISUALS}
                bundle={{ accounts, cases, renewals, projects, tasks, servers }}
                compact
                title="Visual summary"
              />
            )}
            <RenewalForecastCard />
            <SavingsSummaryCard />
            <VendorAuditsPortfolioCard />
          </section>

          <section className="card report-filters" aria-label="Renewal filters">
            <div className="card-body">
              <div className="toolbar">
                <div className="toolbar-left">
                  <div className="search-box">
                    <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                    <input
                      className="input"
                      aria-label="Filter report by customer or product"
                      placeholder="Filter customers or products"
                      value={search}
                      onChange={(e) => setSearch(e.target.value)}
                    />
                  </div>
                  <Combobox
                    className="select"
                    aria-label="Filter by renewal status"
                    value={expiredFilter}
                    onChange={(e) => setExpiredFilter(e.target.value as RenewalFilter)}
                  >
                    <option value="All">Renewal status: All</option>
                    <option value="Active">Active</option>
                    <option value="DueSoon">Due ≤90 days</option>
                    <option value="Expired">Expired</option>
                  </Combobox>
                  <FiltersToggle table={table} />
                  <SavedViews
                    page="reports"
                    current={{ search, expiredFilter, columns: table.filters, sort: table.sort }}
                    onApply={(v) => {
                      setSearch(v.search);
                      setExpiredFilter(v.expiredFilter);
                      table.restore(v.columns, v.sort);
                    }}
                  />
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
                <span className="report-meta" aria-live="polite">
                  Showing {table.rows.length} of {rows.length} customers
                </span>
              </div>
            </div>
          </section>

          <section id="renewal-details" tabIndex={-1} className="card" aria-label="Renewal details">
            <div className="card-header">
              <h2>Renewal details</h2>
              <span className="report-meta">{table.rows.length} shown</span>
            </div>
            <div className="card-body">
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
                    <SortFilterHead table={table} />
                    <tbody>
                      {table.rows.map((r) => (
                        <tr key={r.accountId}>
                          <td className="cell-name">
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
                          <td>{r.startDate === '—' ? '—' : formatTableDate(r.startDate)}</td>
                          <td>{r.endDate === '—' ? '—' : formatTableDate(r.endDate)}</td>
                          <td>
                            {r.daysLeft !== null ? (
                              <span className={`badge ${r.daysLeft <= 30 ? 'badge-red' : r.daysLeft <= 90 ? 'badge-amber' : 'badge-gray'}`}>
                                {r.daysLeft < 0 ? `${-r.daysLeft}d overdue` : `${r.daysLeft}d`}
                              </span>
                            ) : (
                              '—'
                            )}
                          </td>
                          <td>{r.billingSchedule}</td>
                          <td>{r.dealLength}</td>
                          <td>{r.licenseCount.toLocaleString('en-GB')}</td>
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
          </section>
        </>
      )}
    </div>
  );
};
