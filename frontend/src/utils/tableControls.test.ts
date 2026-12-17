import { describe, expect, it } from 'vitest';
import { filterRows, formatTableDate, nextSort, sortRows, TableColumn } from './tableControls';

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
    expect(formatTableDate('2026-12-17T09:00:00Z')).toBe('17/12/2026');
    expect(ids(filterRows(rows, columns, { updated: '17/12' }))).toEqual(['b']);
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
