// Sort and filter for any table: click a column heading to sort, type in the box under it to filter.
// Pure functions here; the hook and header component live in components/TableControls.tsx.
import { formatDate } from './localDate';

export type ColumnType = 'text' | 'number' | 'date';

export interface TableColumn<T> {
  /** Holds a box to fill in, so it's shown even when every row is blank. */
  editable?: boolean;
  key: string;
  label: string;
  /** The value the column sorts and filters on. Return null for an empty cell. */
  value: (row: T) => string | number | boolean | null | undefined;
  type?: ColumnType;
  /** What the filter box matches, when it differs from the sort value (e.g. "Red 45" for a column sorted by score). */
  filterValue?: (row: T) => string;
  /** False for a column of buttons or other controls. Default true. */
  sortable?: boolean;
  filterable?: boolean;
  /** On a list page, left out on laptop-width screens so the table fits without scrolling sideways. */
  lowPriority?: boolean;
}

export type SortDirection = 'asc' | 'desc';

export interface SortState {
  key: string;
  direction: SortDirection;
}

/** How a date shows in the tables (UK style), and so what a filter on it matches. */
export function formatTableDate(value: string | number | null | undefined): string {
  if (value === null || value === undefined || value === '') return '';
  const text = formatDate(value);
  return text === '—' ? String(value) : text;
}

/** The text a column's filter is matched against. */
export function filterText<T>(column: TableColumn<T>, row: T): string {
  if (column.filterValue) return column.filterValue(row);
  const v = column.value(row);
  if (v === null || v === undefined) return '';
  if (column.type === 'date') return formatTableDate(typeof v === 'boolean' ? String(v) : v);
  if (typeof v === 'boolean') return v ? 'yes' : 'no';
  return String(v);
}

function sortKey<T>(column: TableColumn<T>, row: T): string | number | null {
  const v = column.value(row);
  if (v === null || v === undefined || v === '') return null;
  if (column.type === 'date') {
    const t = typeof v === 'number' ? v : Date.parse(String(v));
    return Number.isNaN(t) ? null : t;
  }
  if (column.type === 'number') {
    const n = typeof v === 'number' ? v : Number(v);
    return Number.isNaN(n) ? null : n;
  }
  if (typeof v === 'boolean') return v ? 1 : 0;
  return String(v).toLowerCase();
}

/** Keeps rows whose every filtered column contains its filter text (case-insensitive). */
export function filterRows<T>(rows: T[], columns: TableColumn<T>[], filters: Record<string, string>): T[] {
  const active = columns
    .map((c) => ({ c, needle: (filters[c.key] ?? '').trim().toLowerCase() }))
    .filter((x) => x.needle !== '' && x.c.filterable !== false);
  if (active.length === 0) return rows;
  return rows.filter((row) => active.every(({ c, needle }) => filterText(c, row).toLowerCase().includes(needle)));
}

/** Keys of columns with nothing in any of these rows. None when there are no rows to judge by. */
export function emptyColumns<T>(rows: T[], columns: TableColumn<T>[]): string[] {
  if (rows.length === 0) return [];
  return columns.filter((c) => !c.editable && rows.every((row) => String(c.value(row) ?? '').trim() === '')).map((c) => c.key);
}

/** A project's name without a leading customer name ("Acme - Upgrade" reads "Upgrade"). Display only. */
export function withoutCustomerPrefix(name: string, customer: string): string {
  if (!customer || !name.toLowerCase().startsWith(customer.toLowerCase())) return name;
  const rest = name.slice(customer.length);
  // Only at a word boundary, so customer "Acme" leaves "Acmeville rollout" alone
  if (!/^[\s\-\u2013\u2014:|,]/.test(rest)) return name;
  return rest.replace(/^[\s\-\u2013\u2014:|,]+/, '') || name;
}

/** Sorts a copy of the rows. Empty values always go last; equal values keep their order. */
export function sortRows<T>(rows: T[], columns: TableColumn<T>[], sort: SortState | null): T[] {
  if (!sort) return rows;
  const column = columns.find((c) => c.key === sort.key);
  if (!column) return rows;
  const dir = sort.direction === 'asc' ? 1 : -1;
  return rows
    .map((row, index) => ({ row, index, key: sortKey(column, row) }))
    .sort((a, b) => {
      if (a.key === null && b.key === null) return a.index - b.index;
      if (a.key === null) return 1;
      if (b.key === null) return -1;
      let cmp: number;
      if (typeof a.key === 'number' && typeof b.key === 'number') cmp = a.key - b.key;
      else cmp = String(a.key).localeCompare(String(b.key), 'en-GB', { numeric: true });
      return cmp !== 0 ? cmp * dir : a.index - b.index;
    })
    .map((x) => x.row);
}

/** Clicking a heading: ascending, then descending, then back to the table's own order. */
export function nextSort(current: SortState | null, key: string): SortState | null {
  if (!current || current.key !== key) return { key, direction: 'asc' };
  if (current.direction === 'asc') return { key, direction: 'desc' };
  return null;
}

export interface ColumnPreferences {
  order: string[];
  hidden: string[];
}

export function columnStorageKey(viewKey: string, userKey = 'local'): string {
  return `samsync.tableColumns.${userKey || 'local'}.${viewKey}`;
}

function uniqueStrings(value: unknown): string[] {
  if (!Array.isArray(value)) return [];
  const seen = new Set<string>();
  const out: string[] = [];
  for (const item of value) {
    if (typeof item === 'string' && item && !seen.has(item)) {
      seen.add(item);
      out.push(item);
    }
  }
  return out;
}

export function readColumnPreferences(storageKey: string): ColumnPreferences {
  try {
    const raw = window.localStorage.getItem(storageKey);
    if (!raw) return { order: [], hidden: [] };
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object') return { order: [], hidden: [] };
    const rec = parsed as { order?: unknown; hidden?: unknown };
    return { order: uniqueStrings(rec.order), hidden: uniqueStrings(rec.hidden) };
  } catch {
    return { order: [], hidden: [] };
  }
}

export function writeColumnPreferences(storageKey: string, prefs: ColumnPreferences): void {
  try {
    if (prefs.order.length === 0 && prefs.hidden.length === 0) {
      window.localStorage.removeItem(storageKey);
    } else {
      window.localStorage.setItem(storageKey, JSON.stringify(prefs));
    }
  } catch {
    // Ignore storage errors (private mode / quota)
  }
}

/** Applies saved column order and visibility, keeping new columns and ensuring at least 1 remains visible. */
export function resolveColumns<T>(
  columns: TableColumn<T>[],
  prefs: ColumnPreferences
): { allColumns: TableColumn<T>[]; visibleColumns: TableColumn<T>[]; hiddenKeys: Set<string> } {
  const byKey = new Map(columns.map((c) => [c.key, c]));
  const seen = new Set<string>();
  const allColumns: TableColumn<T>[] = [];
  for (const key of prefs.order) {
    const col = byKey.get(key);
    if (col && !seen.has(key)) {
      seen.add(key);
      allColumns.push(col);
    }
  }
  for (const col of columns) {
    if (!seen.has(col.key)) {
      seen.add(col.key);
      allColumns.push(col);
    }
  }
  const hiddenKeys = new Set(prefs.hidden.filter((k) => byKey.has(k)));
  if (allColumns.length > 0 && hiddenKeys.size >= allColumns.length) {
    hiddenKeys.delete(allColumns[0].key);
  }
  const visibleColumns = allColumns.filter((c) => !hiddenKeys.has(c.key));
  return { allColumns, visibleColumns, hiddenKeys };
}

export function moveColumnOrder(currentKeys: string[], key: string, targetIndex: number): string[] {
  const from = currentKeys.indexOf(key);
  if (from === -1 || currentKeys.length < 2) return currentKeys;
  const to = Math.max(0, Math.min(currentKeys.length - 1, targetIndex));
  if (from === to) return currentKeys;
  const next = [...currentKeys];
  next.splice(from, 1);
  next.splice(to, 0, key);
  return next;
}

export function toggleColumnVisibility(currentHidden: string[], allKeys: string[], key: string): string[] {
  if (!allKeys.includes(key)) return currentHidden;
  const hiddenSet = new Set(currentHidden.filter((k) => allKeys.includes(k)));
  if (hiddenSet.has(key)) {
    hiddenSet.delete(key);
    return [...hiddenSet];
  }
  const visibleCount = allKeys.filter((k) => !hiddenSet.has(k)).length;
  if (visibleCount <= 1) return currentHidden;
  hiddenSet.add(key);
  return [...hiddenSet];
}
