import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it } from 'vitest';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { emptyColumns, TableColumn, withoutCustomerPrefix } from './tableControls';

type Row = { name: string; itxm: string };
const columns: TableColumn<Row>[] = [
  { key: 'name', label: 'Name', value: (r) => r.name },
  { key: 'itxm', label: 'ITXM', value: (r) => r.itxm },
];
const rows: Row[] = [{ name: 'Acme', itxm: '' }];

const List = () => {
  const table = useTableControls(rows, columns, null, 'test');
  return (
    <>
      <FiltersToggle table={table} />
      <table>
        <SortFilterHead table={table} />
        <tbody>
          <tr>
            <td>Acme</td>
            <td />
          </tr>
        </tbody>
      </table>
    </>
  );
};

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('list tables', () => {
  afterEach(() => localStorage.clear());

  it('finds columns that are empty in every row, and none without rows', () => {
    expect(emptyColumns(rows, columns)).toEqual(['itxm']);
    expect(emptyColumns([], columns)).toEqual([]);
  });

  it('strips a leading customer name only at a word boundary', () => {
    expect(withoutCustomerPrefix('Acme - Upgrade', 'Acme')).toBe('Upgrade');
    expect(withoutCustomerPrefix('Acme Upgrade', 'acme')).toBe('Upgrade');
    expect(withoutCustomerPrefix('Acmeville rollout', 'Acme')).toBe('Acmeville rollout');
    expect(withoutCustomerPrefix('Acme', 'Acme')).toBe('Acme');
  });

  it('hides the filter row until asked, remembers the choice, and hides an empty column', () => {
    const open = () => {
      const host = document.createElement('div');
      const root = createRoot(host);
      act(() => root.render(<List />));
      return { host, root };
    };
    const box = (host: HTMLElement) => host.querySelector('[aria-label="Filter by Name"]');
    const first = open();
    expect(box(first.host)).toBeNull();
    expect(first.host.querySelector('style')?.textContent).toContain('~tbody>tr>:nth-child(2){display:none}');
    act(() => first.host.querySelector('button')!.click());
    expect(box(first.host)).not.toBeNull();
    act(() => first.root.unmount());
    const second = open();
    expect(box(second.host)).not.toBeNull();
    act(() => second.root.unmount());
  });
});
