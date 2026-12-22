import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Download } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { SavedViews } from '../components/SavedViews';
import { escapeCsvCell } from '../utils/csv';

// Issue #174: figures from GET /api/reports/case-analytics (worked out on the server, see CaseAnalytics.cs).

interface CloseTimeRow { name: string; closed: number; medianDays: number }
export interface CaseAnalyticsData {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  months: { month: string; opened: number; closed: number }[];
  ageing: { priority: string; days0To7: number; days8To30: number; days31To90: number; over90: number; total: number }[];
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
  const { accounts, cases } = useSamSyncData();
  const [filters, setFilters] = useState<Filters>(defaultFilters);
  const [data, setData] = useState<CaseAnalyticsData | null>(null);
  const [error, setError] = useState('');
  const canExport = can('reporting:export');

  const owners = useMemo(() => [...new Set(cases.map((c) => c.assignedUser).filter(Boolean))].sort(), [cases]);
  const categories = useMemo(() => [...new Set(cases.map((c) => c.category).filter((c): c is string => !!c))].sort(), [cases]);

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
  }, [filters, role]);

  const set = (key: keyof Filters) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) =>
    setFilters((f) => ({ ...f, [key]: e.target.value }));
  const file = (name: string) => `samsync-case-${name}-${filters.from}-to-${filters.to}.csv`;

  const ageingTotals = data
    ? BANDS.map((b) => ({ label: b.label, values: [data.ageing.reduce((s, a) => s + a[b.key], 0)] }))
    : [];

  return (
    <div>
      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <label>
                From{' '}
                <input className="input" type="date" aria-label="From" value={filters.from} max={filters.to} onChange={set('from')} />
              </label>
              <label>
                To <input className="input" type="date" aria-label="To" value={filters.to} min={filters.from} onChange={set('to')} />
              </label>
              <select className="select" aria-label="Customer" value={filters.accountId} onChange={set('accountId')}>
                <option value="">Customer: All</option>
                {accounts.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                  </option>
                ))}
              </select>
              <select className="select" aria-label="Owner" value={filters.owner} onChange={set('owner')}>
                <option value="">Owner: All</option>
                {owners.map((o) => (
                  <option key={o}>{o}</option>
                ))}
              </select>
              <select className="select" aria-label="Source" value={filters.source} onChange={set('source')}>
                <option value="">Source: All</option>
                <option>ServiceNow</option>
                <option>Flexera</option>
              </select>
              <select className="select" aria-label="Category" value={filters.category} onChange={set('category')}>
                <option value="">Category: All</option>
                {categories.map((c) => (
                  <option key={c}>{c}</option>
                ))}
                <option>Uncategorised</option>
              </select>
              <SavedViews page="case-analytics" current={filters} onApply={setFilters} />
              <button type="button" className="btn" onClick={() => setFilters(defaultFilters())}>
                Reset
              </button>
            </div>
          </div>
          {error && (
            <p role="alert" className="orbit-empty">
              {error}
            </p>
          )}
          {!data && !error && <p className="orbit-empty">Working out the figures…</p>}
        </div>
      </div>

      {data && (
        <>
          <Section
            title="Cases opened and closed per month"
            canExport={canExport}
            empty={data.months.every((m) => m.opened === 0 && m.closed === 0)}
            onExport={() => downloadCsv(file('volume'), ['Month', 'Opened', 'Closed'], data.months.map((m) => [m.month, m.opened, m.closed]))}
          >
            <Bars series={['Opened', 'Closed']} rows={data.months.map((m) => ({ label: m.month, values: [m.opened, m.closed] }))} />
            <table className="data-table">
              <thead>
                <tr><th>Month</th><th>Opened</th><th>Closed</th></tr>
              </thead>
              <tbody>
                {data.months.map((m) => (
                  <tr key={m.month}><td>{m.month}</td><td>{m.opened}</td><td>{m.closed}</td></tr>
                ))}
              </tbody>
            </table>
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
                data.ageing.map((a) => [a.priority, ...BANDS.map((b) => a[b.key]), a.total])
              )
            }
          >
            <Bars series={['Open cases']} rows={ageingTotals} />
            <table className="data-table">
              <thead>
                <tr>
                  <th>Priority</th>
                  {BANDS.map((b) => <th key={b.key}>{b.label}</th>)}
                  <th>Total</th>
                </tr>
              </thead>
              <tbody>
                {data.ageing.map((a) => (
                  <tr key={a.priority}>
                    <td>{a.priority}</td>
                    {BANDS.map((b) => <td key={b.key}>{a[b.key]}</td>)}
                    <td>{a.total}</td>
                  </tr>
                ))}
              </tbody>
            </table>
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
              <table className="data-table">
                <thead>
                  <tr><th>{label}</th><th>Cases closed</th><th>Median days to close</th></tr>
                </thead>
                <tbody>
                  {rows.map((r) => (
                    <tr key={r.name}><td>{r.name}</td><td>{r.closed}</td><td>{days(r.medianDays)}</td></tr>
                  ))}
                </tbody>
              </table>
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
            <table className="data-table">
              <thead>
                <tr><th>Customer</th><th>This period</th><th>Previous period</th><th>Change</th></tr>
              </thead>
              <tbody>
                {data.topCustomers.map((c) => (
                  <tr key={c.accountId}>
                    <td>
                      <Link to={`/accounts/${c.accountId}`} className="table-link">{c.accountName}</Link>
                    </td>
                    <td>{c.current}</td>
                    <td>{c.previous}</td>
                    <td>{c.current - c.previous > 0 ? `+${c.current - c.previous}` : c.current - c.previous}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Section>
        </>
      )}
    </div>
  );
};
