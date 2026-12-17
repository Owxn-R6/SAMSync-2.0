import { useMemo, useState } from 'react';
import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';
import { filterRows, nextSort, SortState, sortRows, TableColumn } from '../utils/tableControls';

export interface TableControls<T> {
  columns: TableColumn<T>[];
  rows: T[];
  total: number;
  sort: SortState | null;
  filters: Record<string, string>;
  setFilter: (key: string, value: string) => void;
  toggleSort: (key: string) => void;
  clear: () => void;
  isFiltered: boolean;
}

/** Sort and per-column filter state for a table. Rows come back filtered then sorted. */
export function useTableControls<T>(rows: T[], columns: TableColumn<T>[], initialSort: SortState | null = null): TableControls<T> {
  const [sort, setSort] = useState<SortState | null>(initialSort);
  const [filters, setFilters] = useState<Record<string, string>>({});

  const shown = useMemo(() => sortRows(filterRows(rows, columns, filters), columns, sort), [rows, columns, filters, sort]);

  return {
    columns,
    rows: shown,
    total: rows.length,
    sort,
    filters,
    setFilter: (key, value) => setFilters((f) => ({ ...f, [key]: value })),
    toggleSort: (key) => setSort((s) => nextSort(s, key)),
    clear: () => {
      setFilters({});
      setSort(initialSort);
    },
    isFiltered: Object.values(filters).some((v) => v.trim() !== ''),
  };
}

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
