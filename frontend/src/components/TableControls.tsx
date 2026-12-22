import { useId } from 'react';
import { ArrowDown, ArrowUp, ArrowUpDown, ListFilter } from 'lucide-react';
import { emptyColumns } from '../utils/tableControls';
import type { TableControls } from './useTableControls';

interface HeadProps<T> {
  table: TableControls<T>;
  /** Extra empty heading cells after the columns, e.g. for an actions column. */
  trailingCells?: number;
}

/** Shows or hides a list's per-column filter row. */
export function FiltersToggle<T>({ table }: { table: TableControls<T> }) {
  return (
    <button type="button" className="btn" aria-expanded={table.showFilters} onClick={table.toggleFilters}>
      <ListFilter size={14} aria-hidden="true" /> Filters
    </button>
  );
}

/** The table's <thead>: sortable headings plus a row of filter boxes. */
export function SortFilterHead<T>({ table, trailingCells = 0 }: HeadProps<T>) {
  const id = useId();
  const empty = table.listKey ? emptyColumns(table.rows, table.columns) : [];
  // Each page renders its own cells, so empty columns are hidden by position, in the head and body alike
  const hideColumn = (i: number) => `[data-cols="${id}"]>tr>:nth-child(${i + 1}),[data-cols="${id}"]~tbody>tr>:nth-child(${i + 1}){display:none}`;
  const hideCss = table.columns
    .map((c, i) => {
      if (empty.includes(c.key)) return hideColumn(i);
      const narrow = table.listKey && c.lowPriority && !table.filters[c.key];
      return narrow ? `@media (min-width:961px) and (max-width:1599px){${hideColumn(i)}}` : '';
    })
    .join('');
  return (
    <thead data-cols={id}>
      <tr>
        {table.columns.map((c, i) => {
          const css = i === 0 && hideCss ? <style>{hideCss}</style> : null;
          const active = table.sort?.key === c.key ? table.sort.direction : null;
          if (c.sortable === false) return <th key={c.key}>{css}{c.label}</th>;
          return (
            <th key={c.key} aria-sort={active === 'asc' ? 'ascending' : active === 'desc' ? 'descending' : 'none'}>
              {css}
              <button
                type="button"
                className="th-sort"
                onClick={() => table.toggleSort(c.key)}
                title={`Sort by ${c.label}`}
              >
                {c.label}
                {active === 'asc' ? (
                  <ArrowUp size={12} aria-hidden="true" />
                ) : active === 'desc' ? (
                  <ArrowDown size={12} aria-hidden="true" />
                ) : (
                  <ArrowUpDown size={12} aria-hidden="true" style={{ opacity: 0.35 }} />
                )}
              </button>
            </th>
          );
        })}
        {Array.from({ length: trailingCells }, (_, i) => (
          <th key={`trail-${i}`} />
        ))}
      </tr>
      {table.showFilters && <tr className="th-filter-row">
        {table.columns.map((c) => (
          <th key={c.key}>
            {c.filterable === false ? null : (
              <input
                className="input th-filter"
                aria-label={`Filter by ${c.label}`}
                placeholder="Filter"
                value={table.filters[c.key] ?? ''}
                onChange={(e) => table.setFilter(c.key, e.target.value)}
                onClick={(e) => e.stopPropagation()}
              />
            )}
          </th>
        ))}
        {Array.from({ length: trailingCells }, (_, i) => (
          <th key={`trail-f-${i}`} />
        ))}
      </tr>}
    </thead>
  );
}
