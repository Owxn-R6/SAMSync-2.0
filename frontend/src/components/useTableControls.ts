import { useMemo, useState } from 'react';
import { useListState } from '../hooks/useListState';
import {
  ColumnPreferences,
  columnStorageKey,
  filterRows,
  moveColumnOrder,
  nextSort,
  readColumnPreferences,
  resolveColumns,
  SortState,
  sortRows,
  TableColumn,
  toggleColumnVisibility,
  writeColumnPreferences,
} from '../utils/tableControls';

export interface TableColumnOptions {
  viewKey: string;
  userKey?: string;
}

export interface TableControls<T> {
  columns: TableColumn<T>[];
  allColumns: TableColumn<T>[];
  hiddenColumns: ReadonlySet<string>;
  viewKey?: string;
  moveColumn: (key: string, targetIndex: number) => void;
  toggleColumn: (key: string) => void;
  resetColumns: () => void;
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

const EMPTY_PREFS: ColumnPreferences = { order: [], hidden: [] };

/** Sort, filter, and optional per-user column layout state for a table. Rows come back filtered then sorted. */
export function useTableControls<T>(
  rows: T[],
  columns: TableColumn<T>[],
  initialSort: SortState | null = null,
  listKey?: string,
  columnOptions?: string | TableColumnOptions
): TableControls<T> {
  const storageKey = `samsync.filters.${listKey}`;
  const [filtersOpen, setFiltersOpen] = useState(() => !!listKey && localStorage.getItem(storageKey) === '1');
  // A list page (listKey set) keeps its sort and filters when someone opens a record and comes back
  const [sort, setSort] = useListState<SortState | null>(listKey ? `table.${listKey}.sort` : null, initialSort);
  const [filters, setFilters] = useListState<Record<string, string>>(listKey ? `table.${listKey}.filters` : null, {});

  const viewKey = typeof columnOptions === 'string' ? columnOptions : columnOptions?.viewKey;
  const userKey = typeof columnOptions === 'string' ? 'local' : (columnOptions?.userKey || 'local');
  const colStorageKey = viewKey ? columnStorageKey(viewKey, userKey) : '';
  const [colState, setColState] = useState<{ key: string; prefs: ColumnPreferences }>(() => ({
    key: colStorageKey,
    prefs: colStorageKey ? readColumnPreferences(colStorageKey) : EMPTY_PREFS,
  }));
  const prefs = colStorageKey
    ? (colState.key === colStorageKey ? colState.prefs : readColumnPreferences(colStorageKey))
    : EMPTY_PREFS;

  const resolved = useMemo(
    () => (viewKey ? resolveColumns(columns, prefs) : { allColumns: columns, visibleColumns: columns, hiddenKeys: new Set<string>() }),
    [viewKey, columns, prefs]
  );

  const savePrefs = (next: ColumnPreferences) => {
    if (!colStorageKey) return;
    writeColumnPreferences(colStorageKey, next);
    setColState({ key: colStorageKey, prefs: next });
  };

  const shown = useMemo(
    () => sortRows(filterRows(rows, resolved.visibleColumns, filters), columns, sort),
    [rows, resolved.visibleColumns, columns, filters, sort]
  );

  const isFiltered = resolved.visibleColumns.some((c) => (filters[c.key] ?? '').trim() !== '');
  // A filter in force (e.g. from a saved view) always shows its box
  const showFilters = !listKey || filtersOpen || isFiltered;

  return {
    columns: resolved.visibleColumns,
    allColumns: resolved.allColumns,
    hiddenColumns: resolved.hiddenKeys,
    viewKey,
    moveColumn: (key, targetIndex) => {
      if (!viewKey) return;
      const currentKeys = resolved.allColumns.map((c) => c.key);
      const nextOrder = moveColumnOrder(currentKeys, key, targetIndex);
      if (nextOrder === currentKeys) return;
      savePrefs({ order: nextOrder, hidden: [...resolved.hiddenKeys] });
    },
    toggleColumn: (key) => {
      if (!viewKey) return;
      const allKeys = resolved.allColumns.map((c) => c.key);
      const nextHidden = toggleColumnVisibility([...resolved.hiddenKeys], allKeys, key);
      savePrefs({ order: allKeys, hidden: nextHidden });
    },
    resetColumns: () => {
      if (!colStorageKey) return;
      savePrefs(EMPTY_PREFS);
    },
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
