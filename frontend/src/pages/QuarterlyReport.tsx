import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { ArrowDown, ArrowLeft, ArrowUp, Download, FileDown, Minus, SlidersHorizontal } from 'lucide-react';
import { apiJson, getBlob } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { RecordsButton } from '../components/DrillThrough';
import { FormDialog } from '../components/FormDialog';
import { MineToggle } from '../components/MineToggle';
import { Combobox } from '../components/Combobox';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { formatTableDate, TableColumn } from '../utils/tableControls';
import { escapeCsvCell } from '../utils/csv';
import { DrillRecord } from '../utils/drill';
import './QuarterlyReport.css';

// The management report. Every figure and sentence comes from GET /api/reports/quarterly (rules: QuarterlyFigures.cs); this only shows them.

interface Cell { v: string | number | null; to?: string | null; records?: DrillRecord[] | null }
interface Table { name: string; columns: { label: string; type: 'text' | 'number' | 'date' }[]; rows: Cell[][] }
interface Chart { title: string; series: string[]; rows: { label: string; values: number[] }[] }
interface Section {
  id: string;
  group: string;
  title: string;
  figures: { label: string; value: string; records?: DrillRecord[] | null; note?: string | null }[];
  chart?: Chart | null;
  tables: Table[];
  notes: string[];
}
export interface QuarterlyData {
  quarter: string;
  label: string;
  partial: boolean;
  days: number;
  totalDays: number;
  quarters: { key: string; label: string }[];
  headlines: {
    id: string;
    label: string;
    value: string;
    change: string;
    direction: 'up' | 'down' | 'same';
    verdict: '' | 'better' | 'worse';
    trend: { quarter: string; value: number | null }[];
    records: DrillRecord[];
  }[];
  insights: { text: string; section: string }[];
  sections: Section[];
}
interface Choice { sections: string[]; short: boolean }

const DEFAULT_SECTIONS = ['joining', 'hot', 'contact', 'cases', 'renewals', 'services', 'consultancy', 'charged'];
const BASE = '/reports/quarterly';
const number = (n: number) => n.toLocaleString('en-GB', { maximumFractionDigits: 2 });

const Figure: React.FC<{ label: string; value: string; records?: DrillRecord[] | null }> = ({ label, value, records }) => (
  <RecordsButton what={label} count={records?.length ?? 0} label={`${label}: ${value}, show the records`} records={() => records ?? []} className="quarterly-value">
    {value}
  </RecordsButton>
);

const Figures: React.FC<{ section: Section }> = ({ section }) => (
  <dl className="quarterly-figures">
    {section.figures.map((f) => (
      <div key={f.label}>
        <dt>{f.label}</dt>
        <dd>
          <Figure label={f.label} value={f.value} records={f.records} />
          {f.note && <small>{f.note}</small>}
        </dd>
      </div>
    ))}
  </dl>
);

const Spark: React.FC<{ label: string; points: { quarter: string; value: number | null }[] }> = ({ label, points }) => {
  const known = points.filter((p) => p.value !== null) as { quarter: string; value: number }[];
  if (known.length < 2) return null;
  const min = Math.min(...known.map((p) => p.value));
  const span = Math.max(...known.map((p) => p.value)) - min || 1;
  const xy = points
    .map((p, i) => (p.value === null ? null : `${(i * 100) / (points.length - 1)},${26 - ((p.value - min) * 24) / span}`))
    .filter(Boolean);
  const words = `${label} over ${points.length} quarters: ${points.map((p) => `${p.quarter} ${p.value === null ? 'not known' : number(p.value)}`).join(', ')}`;
  return (
    <svg className="quarterly-spark" viewBox="-2 0 104 28" preserveAspectRatio="none" role="img" aria-label={words}>
      <title>{words}</title>
      <polyline points={xy.join(' ')} />
    </svg>
  );
};

/** Bars in a table, so the numbers are there for everyone. */
const Bars: React.FC<{ chart: Chart }> = ({ chart }) => {
  const max = Math.max(1, ...chart.rows.flatMap((r) => r.values));
  return (
    <table className="quarterly-chart">
      <caption>
        {chart.title}
        {chart.series.length > 1 && (
          <span className="quarterly-legend">
            {chart.series.map((s, i) => (
              <span key={s}>
                <i className={`quarterly-bar series-${i}`} aria-hidden="true" /> {s}
              </span>
            ))}
          </span>
        )}
      </caption>
      <thead className="sr-only">
        <tr>
          <th scope="col">Name</th>
          {chart.series.map((s) => <th scope="col" key={s}>{s}</th>)}
        </tr>
      </thead>
      <tbody>
        {chart.rows.map((r) => (
          <tr key={r.label}>
            <th scope="row">{r.label}</th>
            {r.values.map((v, i) => (
              <td key={chart.series[i]} title={`${r.label}, ${chart.series[i]}: ${number(v)}`}>
                <span className={`quarterly-bar series-${i}`} style={{ width: `${(v * 55) / max}%` }} aria-hidden="true" />
                <span>{number(v)}</span>
              </td>
            ))}
          </tr>
        ))}
      </tbody>
    </table>
  );
};

const shown = (cell: Cell, type: string) =>
  cell.v === null ? '-' : type === 'date' ? formatTableDate(cell.v) : typeof cell.v === 'number' ? number(cell.v) : cell.v;

const DetailTable: React.FC<{ section: string; quarter: string; table: Table }> = ({ section, quarter, table }) => {
  const columns = useMemo<TableColumn<Cell[]>[]>(
    () => table.columns.map((c, i) => ({ key: `c${i}`, label: c.label, type: c.type, value: (r: Cell[]) => r[i].v })),
    [table.columns]
  );
  const controls = useTableControls(table.rows, columns, null, `quarterly-${section}-${table.name}`);
  const exportCsv = () => {
    const text = [table.columns.map((c) => c.label), ...controls.rows.map((r) => r.map((c) => c.v ?? ''))]
      .map((r) => r.map(escapeCsvCell).join(','))
      .join('\n');
    const url = URL.createObjectURL(new Blob([text], { type: 'text/csv;charset=utf-8;' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `quarterly ${quarter} ${table.name}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };
  return (
    <section className="card" aria-label={table.name}>
      <div className="card-header">
        <h3>{table.name}</h3>
        <div className="quarterly-actions">
          <FiltersToggle table={controls} />
          <button type="button" className="btn" aria-label={`Export CSV: ${table.name}`} disabled={controls.rows.length === 0} onClick={exportCsv}>
            <Download size={15} aria-hidden="true" /> Export CSV
          </button>
        </div>
      </div>
      <div className="card-body">
        {table.rows.length === 0 ? (
          <p className="page-desc">Nothing to show for this quarter.</p>
        ) : (
          <div className="table-wrap" tabIndex={0} role="region" aria-label={`${table.name} table`}>
            <table className="data-table">
              <SortFilterHead table={controls} />
              <tbody>
                {controls.rows.map((row, n) => (
                  <tr key={n}>
                    {controls.columns.map((column) => {
                      const i = Number(column.key.slice(1));
                      const cell = row[i];
                      const what = `${table.columns[i].label}, ${row[0].v}`;
                      return (
                        <td key={column.key} className={table.columns[i].type === 'number' ? 'num' : undefined}>
                          {cell.records?.length ? (
                            <RecordsButton what={what} count={cell.records.length} label={`${what}: ${shown(cell, 'number')}, show the records`} records={() => cell.records!} className="count-link">
                              {shown(cell, table.columns[i].type)}
                            </RecordsButton>
                          ) : cell.to ? (
                            <Link to={cell.to} className="table-link">{shown(cell, table.columns[i].type)}</Link>
                          ) : (
                            shown(cell, table.columns[i].type)
                          )}
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </section>
  );
};

export const QuarterlyReport: React.FC = () => {
  const { role } = useRole();
  const { showToast } = useToast();
  const [params, setParams] = useSearchParams();
  const quarter = params.get('quarter') ?? '';
  const mine = params.get('mine') === 'true';
  const open = params.get('section');
  const query = `${quarter ? `quarter=${encodeURIComponent(quarter)}&` : ''}mine=${mine}`;
  const reconnects = useReconnectCount();
  const [loaded, setLoaded] = useState<{ query: string; data?: QuarterlyData; error?: string }>({ query: '' });
  const [choice, setChoice] = useState<Choice>({ sections: DEFAULT_SECTIONS, short: false });
  const [choosing, setChoosing] = useState(false);
  const [making, setMaking] = useState(false);

  useEffect(() => {
    let current = true;
    apiJson<QuarterlyData>(`${BASE}?${query}`, role, { timeoutMs: 60000 })
      .then((data) => current && setLoaded({ query, data }))
      .catch((e: Error) => current && setLoaded({ query, error: e.message }));
    return () => {
      current = false;
    };
  }, [query, role, reconnects]);

  useEffect(() => {
    apiJson<Choice>(`${BASE}/sections`, role)
      .then(setChoice)
      .catch(() => undefined); // the usual sections
  }, [role]);

  const save = (next: Choice) => {
    setChoice(next);
    apiJson(`${BASE}/sections`, role, { method: 'PUT', body: next }).catch(() => showToast("Couldn't save your choice of sections"));
  };

  const go = useCallback(
    (changes: Record<string, string>) =>
      setParams((old) => {
        const next = new URLSearchParams(old);
        next.set('tab', 'quarterly');
        for (const [key, value] of Object.entries(changes)) {
          if (value) next.set(key, value);
          else next.delete(key);
        }
        return next;
      }),
    [setParams]
  );

  const pdf = async () => {
    setMaking(true);
    try {
      const { blob, filename } = await getBlob(`${BASE}/pdf?${query}&sections=${choice.sections.join(',')}&short=${choice.short}`, role);
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = filename || 'Quarterly report.pdf';
      a.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      showToast(e instanceof Error ? e.message : "Couldn't make the PDF");
    } finally {
      setMaking(false);
    }
  };

  const data = loaded.data;
  if (loaded.error && loaded.query === query) return <p role="alert">{loaded.error}</p>;
  if (!data) return <p role="status">Working out the quarter...</p>;

  const detail = data.sections.find((s) => s.id === open);
  const visible = choice.short ? [] : data.sections.filter((s) => choice.sections.includes(s.id));
  const groups = [...new Set(visible.map((s) => s.group))];
  const to = (section: string) => {
    const next = new URLSearchParams(params);
    next.set('tab', 'quarterly');
    next.set('section', section);
    return `?${next}`;
  };

  return (
    <div className="quarterly" aria-busy={loaded.query !== query}>
      <div className="quarterly-bar-top">
        <Combobox className="select" aria-label="Quarter" value={data.quarter} onChange={(e) => go({ quarter: e.target.value })}>
          {data.quarters.map((q) => <option key={q.key} value={q.key}>{q.label}</option>)}
        </Combobox>
        <MineToggle id="quarterly-mine" label="My customers only" checked={mine} onChange={(on) => go({ mine: on ? 'true' : '' })} />
        {data.partial && <span className="badge badge-amber">So far, {data.days} of {data.totalDays} days</span>}
        <span className="quarterly-actions">
          <button type="button" className="btn" onClick={() => setChoosing(true)}>
            <SlidersHorizontal size={15} aria-hidden="true" /> Choose sections
          </button>
          <button type="button" className="btn btn-primary" onClick={pdf} disabled={making || loaded.query !== query}>
            <FileDown size={15} aria-hidden="true" /> {making ? 'Making PDF...' : 'PDF'}
          </button>
        </span>
      </div>

      {detail ? (
        <>
          <button type="button" className="btn" onClick={() => go({ section: '' })}>
            <ArrowLeft size={15} aria-hidden="true" /> Back to the quarterly report
          </button>
          <h2>{detail.title}</h2>
          <section className="card" aria-label={`${detail.title} figures`}>
            <div className="card-body">
              <Figures section={detail} />
              {detail.chart && detail.chart.rows.length > 0 && <Bars chart={detail.chart} />}
              {detail.notes.map((n) => <p className="page-desc" key={n}>{n}</p>)}
            </div>
          </section>
          {detail.tables.map((t) => <DetailTable key={`${detail.id}-${t.name}`} section={detail.id} quarter={data.quarter} table={t} />)}
        </>
      ) : (
        <>
          <section aria-label={`Headline figures, ${data.label}`} className="quarterly-headlines">
            {data.headlines.map((h) => {
              const Icon = h.direction === 'up' ? ArrowUp : h.direction === 'down' ? ArrowDown : Minus;
              return (
                <div className="card quarterly-headline" key={h.id}>
                  <div className="kpi-label">{h.label}</div>
                  <Figure label={h.label} value={h.value} records={h.records} />
                  <div className={`quarterly-change ${h.verdict}`}>
                    <Icon size={13} aria-hidden="true" /> {h.change}
                    {h.verdict && <strong> ({h.verdict})</strong>}
                  </div>
                  <Spark label={h.label} points={h.trend} />
                </div>
              );
            })}
          </section>

          <section className="card" aria-label="Worth knowing">
            <div className="card-header"><h2>Worth knowing</h2></div>
            <div className="card-body">
              {data.insights.length === 0 ? (
                <p>Nothing stands out this quarter.</p>
              ) : (
                <ul className="quarterly-insights">
                  {data.insights.map((i) => <li key={i.text}><Link className="table-link" to={to(i.section)}>{i.text}</Link></li>)}
                </ul>
              )}
            </div>
          </section>

          {groups.map((group) => (
            <section key={group} aria-label={group}>
              <h2 className="quarterly-group">{group}</h2>
              <div className="quarterly-cards">
                {visible.filter((s) => s.group === group).map((s) => (
                  <article className="card" key={s.id} aria-label={s.title}>
                    <div className="card-header">
                      <h3>{s.title}</h3>
                      <button type="button" className="btn" aria-label={`See the detail: ${s.title}`} onClick={() => go({ section: s.id })}>
                        See the detail
                      </button>
                    </div>
                    <div className="card-body">
                      <Figures section={{ ...s, figures: s.figures.slice(0, s.id === 'joining' ? 5 : 4) }} />
                      {s.chart && s.chart.rows.length > 0 && <Bars chart={s.chart} />}
                    </div>
                  </article>
                ))}
              </div>
            </section>
          ))}
        </>
      )}

      {choosing && (
        <FormDialog title="Choose sections" onClose={() => setChoosing(false)}>
          <label className="quarterly-choice">
            <input type="checkbox" checked={choice.short} onChange={(e) => save({ ...choice, short: e.target.checked })} />
            Short view (headline figures and Worth knowing only)
          </label>
          {[...new Set(data.sections.map((s) => s.group))].map((group) => (
            <fieldset key={group} className="quarterly-group-choice" disabled={choice.short}>
              <legend>{group}</legend>
              {data.sections.filter((s) => s.group === group).map((s) => (
                <label className="quarterly-choice" key={s.id}>
                  <input
                    type="checkbox"
                    checked={choice.sections.includes(s.id)}
                    onChange={(e) =>
                      save({ ...choice, sections: data.sections.map((x) => x.id).filter((id) => (id === s.id ? e.target.checked : choice.sections.includes(id))) })
                    }
                  />
                  {s.title}
                </label>
              ))}
            </fieldset>
          ))}
          <div className="quarterly-actions">
            <button type="button" className="btn" onClick={() => save({ sections: data.sections.map((s) => s.id), short: false })}>Show all</button>
            <button type="button" className="btn" onClick={() => save({ sections: DEFAULT_SECTIONS, short: false })}>Reset</button>
          </div>
        </FormDialog>
      )}
    </div>
  );
};
