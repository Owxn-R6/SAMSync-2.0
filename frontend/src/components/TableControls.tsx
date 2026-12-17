import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';
import type { TableControls } from './useTableControls';

interface HeadProps<T> {
  table: TableControls<T>;
  /** Extra empty heading cells after the columns, e.g. for an actions column. */
  trailingCells?: number;
}

/** The table's <thead>: sortable headings plus a row of filter boxes. */
export function SortFilterHead<T>({ table, trailingCells = 0 }: HeadProps<T>) {
  return (
    <thead>
      <tr>
        {table.columns.map((c) => {
          const active = table.sort?.key === c.key ? table.sort.direction : null;
          if (c.sortable === false) return <th key={c.key}>{c.label}</th>;
          return (
            <th key={c.key} aria-sort={active === 'asc' ? 'ascending' : active === 'desc' ? 'descending' : 'none'}>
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
      <tr className="th-filter-row">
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
      </tr>
    </thead>
  );
}
