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
  /** Set for the list pages: their filter row is behind a toggle and columns with no data are hidden. */
  listKey?: string;
  showFilters: boolean;
  toggleFilters: () => void;
}

/** Sort and per-column filter state for a table. Rows come back filtered then sorted. */
export function useTableControls<T>(rows: T[], columns: TableColumn<T>[], initialSort: SortState | null = null, listKey?: string): TableControls<T> {
  const storageKey = `samsync.filters.${listKey}`;
  const [filtersOpen, setFiltersOpen] = useState(() => !!listKey && localStorage.getItem(storageKey) === '1');
  const [sort, setSort] = useState<SortState | null>(initialSort);
  const [filters, setFilters] = useState<Record<string, string>>({});

  const shown = useMemo(() => sortRows(filterRows(rows, columns, filters), columns, sort), [rows, columns, filters, sort]);

  const isFiltered = Object.values(filters).some((v) => v.trim() !== '');
  // A filter in force (e.g. from a saved view) always shows its box
  const showFilters = !listKey || filtersOpen || isFiltered;

  return {
    columns,
    listKey,
    showFilters,
    toggleFilters: () => {
      // Hiding the boxes drops what was typed in them, so nothing filters out of sight
      if (showFilters) setFilters({});
      setFiltersOpen(!showFilters);
      localStorage.setItem(storageKey, showFilters ? '0' : '1');
    },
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
    isFiltered,
  };
}
