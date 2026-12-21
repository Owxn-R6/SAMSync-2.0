import { useMemo, useState } from 'react';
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
  restore: (filters: Record<string, string>, sort: SortState | null) => void;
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
    restore: (nextFilters, nextSort) => {
      setFilters(nextFilters);
      setSort(nextSort);
    },
    isFiltered: Object.values(filters).some((v) => v.trim() !== ''),
  };
}
