import { afterEach, describe, expect, it } from 'vitest';
import {
  columnStorageKey,
  filterRows,
  formatTableDate,
  moveColumnOrder,
  nextSort,
  readColumnPreferences,
  resolveColumns,
  sortRows,
  TableColumn,
  toggleColumnVisibility,
  writeColumnPreferences,
} from './tableControls';

interface Row {
  id: string;
  name: string;
  count: number | null;
  updated: string;
}

const rows: Row[] = [
  { id: 'a', name: 'Beta', count: 10, updated: '2026-12-01T10:00:00Z' },
  { id: 'b', name: 'alpha', count: 2, updated: '2026-12-17T09:00:00Z' },
  { id: 'c', name: 'Gamma', count: null, updated: '' },
];

const columns: TableColumn<Row>[] = [
  { key: 'name', label: 'Name', value: (r) => r.name },
  { key: 'count', label: 'Count', value: (r) => r.count, type: 'number' },
  { key: 'updated', label: 'Updated', value: (r) => r.updated, type: 'date' },
];

const ids = (list: Row[]) => list.map((r) => r.id);

describe('sortRows', () => {
  it('sorts text without case, both ways', () => {
    expect(ids(sortRows(rows, columns, { key: 'name', direction: 'asc' }))).toEqual(['b', 'a', 'c']);
    expect(ids(sortRows(rows, columns, { key: 'name', direction: 'desc' }))).toEqual(['c', 'a', 'b']);
  });

  it('sorts numbers as numbers and dates as dates, with empty values last either way', () => {
    expect(ids(sortRows(rows, columns, { key: 'count', direction: 'asc' }))).toEqual(['b', 'a', 'c']);
    expect(ids(sortRows(rows, columns, { key: 'count', direction: 'desc' }))).toEqual(['a', 'b', 'c']);
    expect(ids(sortRows(rows, columns, { key: 'updated', direction: 'desc' }))).toEqual(['b', 'a', 'c']);
  });

  it('leaves the order alone with no sort', () => {
    expect(ids(sortRows(rows, columns, null))).toEqual(['a', 'b', 'c']);
  });
});

describe('filterRows', () => {
  it('matches each column by contains, ignoring case, and combines columns', () => {
    expect(ids(filterRows(rows, columns, { name: 'A' }))).toEqual(['a', 'b', 'c']);
    expect(ids(filterRows(rows, columns, { name: 'al' }))).toEqual(['b']);
    expect(ids(filterRows(rows, columns, { name: 'a', count: '10' }))).toEqual(['a']);
  });

  it('filters dates on the date as shown', () => {
    expect(formatTableDate('2026-12-17T09:00:00Z')).toBe('17 Dec 2026');
    expect(ids(filterRows(rows, columns, { updated: '17 dec' }))).toEqual(['b']);
  });
});

describe('nextSort', () => {
  it('cycles ascending, descending, then off', () => {
    const a = nextSort(null, 'name');
    expect(a).toEqual({ key: 'name', direction: 'asc' });
    const d = nextSort(a, 'name');
    expect(d).toEqual({ key: 'name', direction: 'desc' });
    expect(nextSort(d, 'name')).toBeNull();
    expect(nextSort(d, 'count')).toEqual({ key: 'count', direction: 'asc' });
  });
});

describe('column preferences', () => {
  afterEach(() => localStorage.clear());

  it('handles missing, corrupt, and valid preferences in localStorage', () => {
    const key = columnStorageKey('accounts', 'user-1');
    expect(readColumnPreferences(key)).toEqual({ order: [], hidden: [] });

    localStorage.setItem(key, '{not-json');
    expect(readColumnPreferences(key)).toEqual({ order: [], hidden: [] });

    localStorage.setItem(key, 'null');
    expect(readColumnPreferences(key)).toEqual({ order: [], hidden: [] });

    writeColumnPreferences(key, { order: ['updated', 'name', 'name'], hidden: ['count'] });
    expect(readColumnPreferences(key)).toEqual({ order: ['updated', 'name'], hidden: ['count'] });
  });

  it('resolves stale/new column keys and never hides all columns', () => {
    const resolved = resolveColumns(columns, {
      order: ['updated', 'removed-col', 'name'],
      hidden: ['removed-col', 'count'],
    });
    expect(resolved.allColumns.map((c) => c.key)).toEqual(['updated', 'name', 'count']);
    expect(resolved.visibleColumns.map((c) => c.key)).toEqual(['updated', 'name']);

    const allHidden = resolveColumns(columns, {
      order: ['updated', 'name', 'count'],
      hidden: ['updated', 'name', 'count'],
    });
    expect(allHidden.visibleColumns.map((c) => c.key)).toEqual(['updated']);
  });

  it('moves columns and guards the last visible column when toggling', () => {
    expect(moveColumnOrder(['name', 'count', 'updated'], 'updated', 0)).toEqual(['updated', 'name', 'count']);
    expect(moveColumnOrder(['name', 'count', 'updated'], 'name', 99)).toEqual(['count', 'updated', 'name']);

    const keys = ['name', 'count', 'updated'];
    let hidden = toggleColumnVisibility([], keys, 'count');
    expect(hidden).toEqual(['count']);
    hidden = toggleColumnVisibility(hidden, keys, 'updated');
    expect(hidden).toEqual(['count', 'updated']);
    // Last visible column ('name') cannot be hidden
    expect(toggleColumnVisibility(hidden, keys, 'name')).toEqual(['count', 'updated']);
    // Restoring works
    expect(toggleColumnVisibility(hidden, keys, 'count')).toEqual(['updated']);
  });
});
