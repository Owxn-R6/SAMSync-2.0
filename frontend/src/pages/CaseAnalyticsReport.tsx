import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Download } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { SavedViews } from '../components/SavedViews';
import { escapeCsvCell } from '../utils/csv';
import { Combobox } from '../components/Combobox';
import { RecordsButton } from '../components/DrillThrough';
import { CaseDriversTable, CaseDriverSummary } from '../components/CaseDrivers';
import { showThem } from '../utils/drill';
import { AnalyticsCase, analyticsCases, caseCategoryName, caseOwner } from '../utils/caseAnalyticsDrill';

// Issue #174: figures from GET /api/reports/case-analytics (worked out on the server, see CaseAnalytics.cs).

interface CloseTimeRow { name: string; closed: number; medianDays: number }
interface AgeingRow { name: string; days0To7: number; days8To30: number; days31To90: number; over90: number; total: number }
interface TrendRow { id: string; name: string; counts: number[]; total: number }
export interface CaseAnalyticsData {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  months: { month: string; opened: number; closed: number }[];
  ageing: AgeingRow[];
  ageingByOwner: AgeingRow[];
  vendor: { source: string; closed: number; medianDays: number; open: number; medianOpenDays: number }[];
  categoryTrend: TrendRow[];
  customerMonthly: TrendRow[];
  productTrend: TrendRow[];
  /** Case id to product, for cases linked to a problem that names one. */
  caseProducts: Record<string, string>;
  drivers: CaseDriverSummary;
  closeByPriority: CloseTimeRow[];
  closeByCategory: CloseTimeRow[];
  topCustomers: { accountId: string; accountName: string; current: number; previous: number }[];
}

interface Filters { from: string; to: string; accountId: string; owner: string; source: string; category: string }

const iso = (d: Date) => d.toISOString().slice(0, 10);
// Same default as the API: the last 12 calendar months, this one included
const defaultFilters = (): Filters => {
  const now = new Date();
  return {
    from: iso(new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - 11, 1))),
    to: iso(now),
    accountId: '',
    owner: '',
    source: '',
    category: '',
  };
};

const BANDS = [
  { key: 'days0To7', label: '0–7 days' },
  { key: 'days8To30', label: '8–30 days' },
  { key: 'days31To90', label: '31–90 days' },
  { key: 'over90', label: 'Over 90 days' },
] as const;

const days = (n: number) => n.toLocaleString('en-GB', { maximumFractionDigits: 1 });

function downloadCsv(file: string, header: string[], rows: (string | number)[][]) {
  const text = [header, ...rows].map((r) => r.map(escapeCsvCell).join(',')).join('\n');
  const url = URL.createObjectURL(new Blob([text], { type: 'text/csv;charset=utf-8;' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = file;
  a.click();
  URL.revokeObjectURL(url);
}

const CUSTOMER_ROWS = 20;

/** A figure that opens its cases: `what` in words, `pick` the rule it was counted by. */
type Figure = (n: number, what: string, pick: (x: AnalyticsCase) => boolean) => React.ReactNode;

const AgeingTable: React.FC<{ label: string; rows: AgeingRow[]; figure: Figure; nameOf: (x: AnalyticsCase) => string }> = ({ label, rows, figure, nameOf }) => (
  <div className="table-wrap">
    <table className="data-table">
      <thead>
        <tr>
          <th scope="col">{label}</th>
          {BANDS.map((b) => <th scope="col" className="num" key={b.key}>{b.label}</th>)}
          <th scope="col" className="num">Total</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((a) => (
          <tr key={a.name}>
            <td className="cell-name">{a.name}</td>
            {BANDS.map((b, i) => (
              <td className="num" key={b.key}>
                {figure(a[b.key], `open cases for ${a.name}, ${b.label}`, (x) => x.c.isActive && x.band === i && nameOf(x).toLowerCase() === a.name.toLowerCase())}
              </td>
            ))}
            <td className="num">{figure(a.total, `open cases for ${a.name}`, (x) => x.c.isActive && nameOf(x).toLowerCase() === a.name.toLowerCase())}</td>
          </tr>
        ))}
      </tbody>
    </table>
  </div>
);

/** Rows against months, each cell tinted by its count (one hue, darker is more); the number is always shown. */
const MonthTable: React.FC<{ label: string; months: string[]; rows: TrendRow[]; link?: (id: string) => string; figure: Figure; idOf: (x: AnalyticsCase) => string; inRange: (day: string) => boolean }> = ({ label, months, rows, link, figure, idOf, inRange }) => {
  const max = Math.max(1, ...rows.flatMap((r) => r.counts));
  return (
    <div className="table-wrap">
      <table className="data-table">
        <thead>
          <tr>
            <th scope="col">{label}</th>
            {months.map((m) => <th scope="col" className="num" key={m}>{m}</th>)}
            <th scope="col" className="num">Total</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td className="cell-name">{link ? <Link to={link(r.id)} className="table-link">{r.name}</Link> : r.name}</td>
              {r.counts.map((n, i) => (
                <td className="num" key={months[i]} style={n ? { background: `color-mix(in srgb, var(--accent) ${Math.round((n / max) * 40)}%, transparent)` } : undefined}>
                  {figure(n, `cases opened for ${r.name} in ${months[i]}`, (x) => idOf(x).toLowerCase() === r.id.toLowerCase() && inRange(x.opened) && x.opened.startsWith(months[i]))}
                </td>
              ))}
              <td className="num">{figure(r.total, `cases opened for ${r.name}`, (x) => idOf(x).toLowerCase() === r.id.toLowerCase() && inRange(x.opened))}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
};

const ageingCsv = (rows: AgeingRow[]) => rows.map((a) => [a.name, ...BANDS.map((b) => a[b.key]), a.total]);

/** Horizontal bars, one row per label, one or two series, scaled to the largest value. */
const Bars: React.FC<{ rows: { label: string; values: number[] }[]; series: string[]; format?: (n: number) => string }> = ({
  rows,
  series,
  format = (n) => n.toLocaleString('en-GB'),
}) => {
  const max = Math.max(1, ...rows.flatMap((r) => r.values));
  return (
    <div className="ca-bars" aria-hidden="true">
      {series.length > 1 && (
        <div className="ca-legend">
          {series.map((s, i) => (
            <span key={s}>
              <i className={`ca-swatch ca-s${i}`} /> {s}
            </span>
          ))}
        </div>
      )}
      {rows.map((r) => (
        <div className="ca-row" key={r.label}>
          <span className="ca-label">{r.label}</span>
          <div className="ca-tracks">
            {r.values.map((v, i) => (
              <div className="ca-track" key={series[i]}>
                <div className={`ca-bar ca-s${i}`} style={{ width: `${(v / max) * 100}%` }} />
                <span className="ca-value">{format(v)}</span>
              </div>
            ))}
          </div>
        </div>
      ))}
    </div>
  );
};

const Section: React.FC<{ title: string; note?: string; canExport: boolean; onExport: () => void; empty: boolean; children: React.ReactNode }> = ({
  title,
  note,
  canExport,
  onExport,
  empty,
  children,
}) => (
  <section className="card" style={{ marginTop: 16 }} aria-label={title}>
    <div className="card-header">
      <div>
        <h3>{title}</h3>
        {note && <p className="page-desc" style={{ margin: '4px 0 0' }}>{note}</p>}
      </div>
      <button type="button" className="btn" disabled={!canExport || empty} onClick={onExport}>
        <Download size={15} aria-hidden="true" /> Export CSV
      </button>
    </div>
    <div className="card-body">{empty ? <p className="orbit-empty">No cases match.</p> : children}</div>
  </section>
);

export const CaseAnalyticsReport: React.FC = () => {
  const { can, role } = useRole();
  const { accounts, cases, loadClosedCases, allCasesLoaded } = useSamSyncData();
  const [filters, setFilters] = useState<Filters>(defaultFilters);
  const [data, setData] = useState<CaseAnalyticsData | null>(null);
  const [error, setError] = useState('');
  const [search, setSearch] = useState('');
  const canExport = can('reporting:export');

  const owners = useMemo(() => [...new Set(cases.map((c) => c.assignedUser).filter(Boolean))].sort(), [cases]);
  const categories = useMemo(() => [...new Set(cases.map((c) => c.category).filter((c): c is string => !!c))].sort(), [cases]);

  const reconnects = useReconnectCount();
  useEffect(() => {
    let live = true;
    const query = new URLSearchParams(Object.entries(filters).filter(([, v]) => v !== '')).toString();
    fetchWithFallback<CaseAnalyticsData | null>(`/reports/case-analytics?${query}`, role, null)
      .then((res) => {
        if (!live) return;
        setData(res.data);
        setError(res.data ? '' : "Case analytics can't be read here right now.");
      })
      .catch(() => {
        if (!live) return;
        setData(null); // never show figures for other filters under an error
        setError("Case analytics can't be read right now. Check the dates and try again.");
      });
    return () => {
      live = false;
    };
  }, [filters, role, reconnects]);

  const set = (key: keyof Filters) => (e: { target: { value: string } }) =>
    setFilters((f) => ({ ...f, [key]: e.target.value }));
  const file = (name: string) => `samsync-case-${name}-${filters.from}-to-${filters.to}.csv`;

  const ageingTotals = data
    ? BANDS.map((b) => ({ label: b.label, values: [data.ageing.reduce((s, a) => s + a[b.key], 0)] }))
    : [];
  const months = data?.months.map((m) => m.month) ?? [];
  const trendCsv = (rows: TrendRow[]) => rows.map((r) => [r.name, ...r.counts, r.total]);
  const matches = data?.customerMonthly.filter((c) => c.name.toLowerCase().includes(search.trim().toLowerCase())) ?? [];
  const summary = data
    ? {
        opened: data.months.reduce((s, m) => s + m.opened, 0),
        closed: data.months.reduce((s, m) => s + m.closed, 0),
        openNow: data.ageing.reduce((s, a) => s + a.total, 0),
        over90: data.ageing.reduce((s, a) => s + a.over90, 0),
      }
    : null;

  const inRange = (day: string) => !!data && day >= data.from && day <= data.to;
  const figure: Figure = (n, what, pick) => (
    <RecordsButton
      what={what}
      count={n}
      label={showThem(n, what)}
      // Closed cases aren't loaded until somebody asks for them
      onOpen={() => void loadClosedCases().catch(() => {})}
      note={allCasesLoaded ? undefined : <p className="page-desc">Closed cases are still loading.</p>}
      records={() =>
        analyticsCases(cases, filters, pick).map(({ c }) => ({ id: c.id, label: `${c.caseNumber}, ${c.accountName}: ${c.shortDescription}`, to: `/cases/${c.id}` }))
      }
    >
      {n.toLocaleString('en-GB')}
    </RecordsButton>
  );
  const months12 = { figure, inRange };

  return (
    <div>
      {summary && (
        <div role="region" aria-label="Case analytics summary">
          <div className="kpi-grid kpi-compact">
            <div className="kpi-card">
              <div className="kpi-label">Opened in period</div>
              <div className="kpi-value">{figure(summary.opened, 'cases opened in the period', (x) => inRange(x.opened))}</div>
            </div>
            <div className="kpi-card">
              <div className="kpi-label">Closed in period</div>
              <div className="kpi-value">{figure(summary.closed, 'cases closed in the period', (x) => inRange(x.closed))}</div>
            </div>
            <div className="kpi-card">
              <div className="kpi-label">Open now</div>
              <div className="kpi-value">{figure(summary.openNow, 'open cases', (x) => x.c.isActive)}</div>
            </div>
            <div className="kpi-card">
              <div className="kpi-label">Open &gt; 90 days</div>
              <div className="kpi-value">{figure(summary.over90, 'cases open over 90 days', (x) => x.c.isActive && x.band === 3)}</div>
            </div>
          </div>
        </div>
      )}

      <div className="card report-filters" role="region" aria-label="Case analytics filters">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <label className="report-field">
                From
                <input className="input" type="date" aria-label="From" value={filters.from} max={filters.to} onChange={set('from')} />
              </label>
              <label className="report-field">
                To
                <input className="input" type="date" aria-label="To" value={filters.to} min={filters.from} onChange={set('to')} />
              </label>
              <Combobox className="select" aria-label="Customer" value={filters.accountId} onChange={set('accountId')}>
                <option value="">Customer: All</option>
                {accounts.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                  </option>
                ))}
              </Combobox>
              <Combobox className="select" aria-label="Owner" value={filters.owner} onChange={set('owner')}>
                <option value="">Owner: All</option>
                {owners.map((o) => (
                  <option key={o}>{o}</option>
                ))}
              </Combobox>
              <Combobox className="select" aria-label="Source" value={filters.source} onChange={set('source')}>
                <option value="">Source: All</option>
                <option>ServiceNow</option>
                <option>Flexera</option>
              </Combobox>
              <Combobox className="select" aria-label="Category" value={filters.category} onChange={set('category')}>
                <option value="">Category: All</option>
                {categories.map((c) => (
                  <option key={c}>{c}</option>
                ))}
                <option>Uncategorised</option>
              </Combobox>
              <SavedViews page="case-analytics" current={filters} onApply={setFilters} />
              <button type="button" className="btn" onClick={() => setFilters(defaultFilters())}>
                Reset
              </button>
            </div>
          </div>
        </div>
      </div>

      {error && (
        <div className="card">
          <div className="card-body">
            <p role="alert" className="orbit-empty">
              {error}
            </p>
          </div>
        </div>
      )}
      {!data && !error && (
        <div className="card">
          <div className="card-body">
            <p className="orbit-empty">Working out the figures…</p>
          </div>
        </div>
      )}

      {data && (
        <div role="region" aria-label="Case analytics details">
          <Section
            title="Case drivers"
            note="This month against the usual month, whatever the date range. The customer, owner, source and category filters apply."
            canExport={canExport}
            empty={data.drivers.thisMonth === 0 && data.drivers.rows.length === 0}
            onExport={() =>
              downloadCsv(
                file('drivers'),
                ['Kind', 'Name', 'This month', 'Usual month', 'Spike'],
                data.drivers.rows.map((r) => [r.kind, r.name, r.thisMonth, Math.round(r.average * 10) / 10, r.spike ? 'Yes' : 'No'])
              )
            }
          >
            <CaseDriversTable drivers={data.drivers} />
          </Section>

          <Section
            title="Cases opened and closed per month"
            canExport={canExport}
            empty={data.months.every((m) => m.opened === 0 && m.closed === 0)}
            onExport={() => downloadCsv(file('volume'), ['Month', 'Opened', 'Closed'], data.months.map((m) => [m.month, m.opened, m.closed]))}
          >
            <Bars series={['Opened', 'Closed']} rows={data.months.map((m) => ({ label: m.month, values: [m.opened, m.closed] }))} />
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr><th scope="col">Month</th><th scope="col" className="num">Opened</th><th scope="col" className="num">Closed</th></tr>
                </thead>
                <tbody>
                  {data.months.map((m) => (
                    <tr key={m.month}>
                      <td>{m.month}</td>
                      <td className="num">{figure(m.opened, `cases opened in ${m.month}`, (x) => inRange(x.opened) && x.opened.startsWith(m.month))}</td>
                      <td className="num">{figure(m.closed, `cases closed in ${m.month}`, (x) => inRange(x.closed) && x.closed.startsWith(m.month))}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Section>

          <Section
            title="Open case ageing by priority"
            note="Cases open today, whatever the date range."
            canExport={canExport}
            empty={data.ageing.length === 0}
            onExport={() =>
              downloadCsv(
                file('ageing'),
                ['Priority', ...BANDS.map((b) => b.label), 'Total'],
                ageingCsv(data.ageing)
              )
            }
          >
            <Bars series={['Open cases']} rows={ageingTotals} />
            <AgeingTable label="Priority" rows={data.ageing} figure={figure} nameOf={(x) => x.c.priority} />
          </Section>

          <Section
            title="Open case ageing by owner"
            note="Cases open today, whatever the date range."
            canExport={canExport}
            empty={data.ageingByOwner.length === 0}
            onExport={() => downloadCsv(file('ageing-by-owner'), ['Owner', ...BANDS.map((b) => b.label), 'Total'], ageingCsv(data.ageingByOwner))}
          >
            <AgeingTable label="Owner" rows={data.ageingByOwner} figure={figure} nameOf={(x) => caseOwner(x.c)} />
          </Section>

          <Section
            title="Vendor case turnaround"
            note="Days from raising a vendor case to closing it, for those closed in the date range. Vendor response times aren't recorded."
            canExport={canExport}
            empty={data.vendor.length === 0}
            onExport={() =>
              downloadCsv(
                file('vendor-turnaround'),
                ['Source', 'Closed', 'Median days to close', 'Open now', 'Median days open'],
                data.vendor.map((v) => [v.source, v.closed, v.closed ? v.medianDays : '', v.open, v.open ? v.medianOpenDays : ''])
              )
            }
          >
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr><th scope="col">Source</th><th scope="col" className="num">Closed</th><th scope="col" className="num">Median days to close</th><th scope="col" className="num">Open now</th><th scope="col" className="num">Median days open</th></tr>
                </thead>
                <tbody>
                  {data.vendor.map((v) => (
                    <tr key={v.source}>
                      <td>{v.source}</td>
                      <td className="num">{figure(v.closed, `vendor cases from ${v.source} closed`, (x) => x.c.isVendorCase && x.c.caseSource?.toLowerCase() === v.source.toLowerCase() && inRange(x.closed))}</td>
                      <td className="num">{v.closed ? days(v.medianDays) : '—'}</td>
                      <td className="num">{figure(v.open, `open vendor cases from ${v.source}`, (x) => x.c.isVendorCase && x.c.caseSource?.toLowerCase() === v.source.toLowerCase() && x.c.isActive)}</td>
                      <td className="num">{v.open ? days(v.medianOpenDays) : '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Section>

          <Section
            title="Cases opened by category per month"
            canExport={canExport}
            empty={data.categoryTrend.length === 0}
            onExport={() => downloadCsv(file('category-trend'), ['Category', ...months, 'Total'], trendCsv(data.categoryTrend))}
          >
            <MonthTable label="Category" months={months} rows={data.categoryTrend} idOf={(x) => caseCategoryName(x.c)} {...months12} />
          </Section>

          <Section
            title="Cases opened by product per month"
            note="Only cases linked to a problem that names a product."
            canExport={canExport}
            empty={data.productTrend.length === 0}
            onExport={() => downloadCsv(file('product-trend'), ['Product', ...months, 'Total'], trendCsv(data.productTrend))}
          >
            <MonthTable label="Product" months={months} rows={data.productTrend} idOf={(x) => data.caseProducts[x.c.id] ?? ''} {...months12} />
          </Section>

          <Section
            title="Cases opened per customer per month"
            note="Unmapped ServiceNow cases are left out. The export has every customer."
            canExport={canExport}
            empty={data.customerMonthly.length === 0}
            onExport={() => downloadCsv(file('customer-volume'), ['Customer', ...months, 'Total'], trendCsv(data.customerMonthly))}
          >
            <div className="toolbar">
              <div className="toolbar-left">
                <input
                  className="input"
                  type="search"
                  aria-label="Search customers"
                  placeholder="Search customers"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <span className="report-meta" aria-live="polite">
                Showing {Math.min(matches.length, CUSTOMER_ROWS)} of {matches.length} customers.
              </span>
            </div>
            <MonthTable label="Customer" months={months} rows={matches.slice(0, CUSTOMER_ROWS)} link={(id) => `/accounts/${id}`} idOf={(x) => x.c.accountId} {...months12} />
          </Section>

          {(
            [
              ['priority', 'Median days to close by priority', 'Priority', data.closeByPriority],
              ['category', 'Median days to close by category', 'Category', data.closeByCategory],
            ] as const
          ).map(([key, title, label, rows]) => (
            <Section
              key={key}
              title={title}
              note="Cases closed in the date range."
              canExport={canExport}
              empty={rows.length === 0}
              onExport={() => downloadCsv(file(`close-by-${key}`), [label, 'Cases closed', 'Median days to close'], rows.map((r) => [r.name, r.closed, r.medianDays]))}
            >
              <Bars series={['Median days']} format={days} rows={rows.map((r) => ({ label: r.name, values: [r.medianDays] }))} />
              <div className="table-wrap">
                <table className="data-table">
                  <thead>
                    <tr><th scope="col">{label}</th><th scope="col" className="num">Cases closed</th><th scope="col" className="num">Median days to close</th></tr>
                  </thead>
                  <tbody>
                    {rows.map((r) => (
                      <tr key={r.name}>
                        <td>{r.name}</td>
                        <td className="num">{figure(r.closed, `cases closed for ${r.name}`, (x) => inRange(x.closed) && (key === 'priority' ? x.c.priority : caseCategoryName(x.c)) === r.name)}</td>
                        <td className="num">{days(r.medianDays)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </Section>
          ))}

          <Section
            title="Top customers by cases opened"
            note={`${data.from} to ${data.to}, against ${data.previousFrom} to ${data.previousTo}. Unmapped ServiceNow cases are left out.`}
            canExport={canExport}
            empty={data.topCustomers.length === 0}
            onExport={() =>
              downloadCsv(
                file('top-customers'),
                ['Customer', 'This period', 'Previous period', 'Change'],
                data.topCustomers.map((c) => [c.accountName, c.current, c.previous, c.current - c.previous])
              )
            }
          >
            <Bars
              series={['This period', 'Previous period']}
              rows={data.topCustomers.map((c) => ({ label: c.accountName, values: [c.current, c.previous] }))}
            />
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr><th scope="col">Customer</th><th scope="col" className="num">This period</th><th scope="col" className="num">Previous period</th><th scope="col" className="num">Change</th></tr>
                </thead>
                <tbody>
                  {data.topCustomers.map((c) => (
                    <tr key={c.accountId}>
                      <td className="cell-name">
                        <Link to={`/accounts/${c.accountId}`} className="table-link">{c.accountName}</Link>
                      </td>
                      <td className="num">{figure(c.current, `cases opened for ${c.accountName} this period`, (x) => x.c.accountId === c.accountId && inRange(x.opened))}</td>
                      <td className="num">{figure(c.previous, `cases opened for ${c.accountName} in the previous period`, (x) => x.c.accountId === c.accountId && x.opened >= data.previousFrom && x.opened <= data.previousTo)}</td>
                      <td className="num">{c.current - c.previous > 0 ? `+${c.current - c.previous}` : c.current - c.previous}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Section>
        </div>
      )}
    </div>
  );
};
