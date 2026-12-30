import axe from 'axe-core';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it } from 'vitest';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { emptyColumns, TableColumn, withoutCustomerPrefix } from './tableControls';

type Row = { name: string; itxm: string; owner?: string };
const columns: TableColumn<Row>[] = [
  { key: 'name', label: 'Name', value: (r) => r.name },
  { key: 'itxm', label: 'ITXM', value: (r) => r.itxm },
];
const rows: Row[] = [{ name: 'Acme', itxm: '' }];

const customColumns: TableColumn<Row>[] = [
  { key: 'name', label: 'Name', value: (r) => r.name },
  { key: 'owner', label: 'Owner', value: (r) => r.owner ?? '' },
  { key: 'itxm', label: 'ITXM', value: (r) => r.itxm },
];
const customRows: Row[] = [
  { name: 'Beta', owner: 'Sam', itxm: 'Alex' },
  { name: 'Alpha', owner: 'Jo', itxm: 'Pat' },
];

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

const CustomList = ({ userKey = 'u1', cols = customColumns }: { userKey?: string; cols?: TableColumn<Row>[] }) => {
  const table = useTableControls(customRows, cols, null, 'custom-list', { viewKey: 'custom-view', userKey });
  return (
    <>
      <FiltersToggle table={table} />
      <table>
        <SortFilterHead table={table} />
        <tbody>
          {table.rows.map((r) => (
            <tr key={r.name}>
              {table.columns.map((c) => (
                <td key={c.key}>{String(c.value(r) ?? '')}</td>
              ))}
            </tr>
          ))}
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
    expect(emptyColumns(rows, columns.map((c) => ({ ...c, editable: true })))).toEqual([]);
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

  it('does not show Columns chooser on unopted tables', () => {
    const host = document.createElement('div');
    const root = createRoot(host);
    act(() => root.render(<List />));
    const buttons = [...host.querySelectorAll('button')].map((b) => b.textContent?.trim());
    expect(buttons).toEqual(['Filters', 'Name', 'ITXM']);
    expect(buttons.some((b) => b?.includes('Columns'))).toBe(false);
    act(() => root.unmount());
  });

  it('supports keyboard move up/down, drag-and-drop reorder, hide/restore with last-visible guard, persistence, reset, sorting/filtering, and a11y', async () => {
    const mount = (userKey = 'u1', cols = customColumns) => {
      const host = document.body.appendChild(document.createElement('div'));
      const root = createRoot(host);
      act(() => root.render(<CustomList userKey={userKey} cols={cols} />));
      return { host, root };
    };
    const headers = (host: HTMLElement) => [...host.querySelectorAll('thead tr:first-child th')].map((th) => th.textContent?.trim());
    const firstRowCells = (host: HTMLElement) => [...host.querySelectorAll('tbody tr:first-child td')].map((td) => td.textContent);
    const colBtn = (host: HTMLElement) => [...host.querySelectorAll('button')].find((b) => b.textContent?.includes('Columns'))!;

    const first = mount('u1');
    expect(headers(first.host)).toEqual(['Name', 'Owner', 'ITXM']);
    expect(firstRowCells(first.host)).toEqual(['Beta', 'Sam', 'Alex']);

    // Open Columns chooser and verify WCAG 2.1 AA
    act(() => colBtn(first.host).click());
    const dialog = first.host.querySelector('[role="dialog"][aria-label="Customize columns"]');
    expect(dialog).not.toBeNull();
    const axeResults = await axe.run(first.host, {
      runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(axeResults.violations).toEqual([]);

    // Keyboard Move Up on ITXM moves it before Owner
    act(() => (first.host.querySelector('[aria-label="Move ITXM up"]') as HTMLButtonElement).click());
    expect(headers(first.host)).toEqual(['Name', 'ITXM', 'Owner']);
    expect(firstRowCells(first.host)).toEqual(['Beta', 'Alex', 'Sam']);

    // Drag-and-drop Owner to first position (Name)
    const items = first.host.querySelectorAll<HTMLLIElement>('.col-chooser-item');
    const ownerItem = [...items].find((el) => el.dataset.columnKey === 'owner')!;
    const nameItem = [...items].find((el) => el.dataset.columnKey === 'name')!;
    act(() => {
      ownerItem.dispatchEvent(new Event('dragstart', { bubbles: true }));
    });
    act(() => {
      nameItem.dispatchEvent(new Event('dragover', { bubbles: true, cancelable: true }));
    });
    act(() => {
      nameItem.dispatchEvent(new Event('drop', { bubbles: true, cancelable: true }));
    });
    expect(headers(first.host)).toEqual(['Owner', 'Name', 'ITXM']);
    expect(firstRowCells(first.host)).toEqual(['Sam', 'Beta', 'Alex']);

    // Hide Owner and ITXM; last visible column (Name) checkbox becomes disabled
    const checkboxFor = (labelText: string) =>
      [...first.host.querySelectorAll<HTMLLabelElement>('.col-chooser-label')]
        .find((l) => l.textContent?.trim() === labelText)!
        .querySelector('input')!;
    act(() => checkboxFor('Owner').click());
    act(() => checkboxFor('ITXM').click());
    expect(headers(first.host)).toEqual(['Name']);
    expect(firstRowCells(first.host)).toEqual(['Beta']);
    expect(checkboxFor('Name').disabled).toBe(true);

    // Restore Owner so 2 columns are visible, and close with Escape
    act(() => checkboxFor('Owner').click());
    expect(headers(first.host)).toEqual(['Owner', 'Name']);
    act(() => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })));
    expect(first.host.querySelector('[role="dialog"]')).toBeNull();
    expect(document.activeElement).toBe(colBtn(first.host));

    // Sorting still works after customizing columns
    act(() => (first.host.querySelector('button[title="Sort by Name"]') as HTMLButtonElement).click());
    expect(firstRowCells(first.host)).toEqual(['Jo', 'Alpha']);

    // Filtering still works after customizing columns
    const filtersBtn = [...first.host.querySelectorAll('button')].find((b) => b.textContent?.includes('Filters'))!;
    act(() => filtersBtn.click());
    const ownerFilter = first.host.querySelector('[aria-label="Filter by Owner"]') as HTMLInputElement;
    act(() => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
      setter.call(ownerFilter, 'Sam');
      ownerFilter.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(first.host.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(firstRowCells(first.host)).toEqual(['Sam', 'Beta']);

    act(() => first.root.unmount());
    first.host.remove();

    // Persisted per user across remounts, even with newly added column keys
    const remounted = mount('u1', [...customColumns, { key: 'extra', label: 'Extra', value: () => 'X' }]);
    expect(headers(remounted.host)).toEqual(['Owner', 'Name', 'Extra']);

    // Different user keeps default layout
    const otherUser = mount('u2');
    expect(headers(otherUser.host)).toEqual(['Name', 'Owner', 'ITXM']);
    act(() => otherUser.root.unmount());
    otherUser.host.remove();

    // Reset defaults restores original order & visibility
    act(() => colBtn(remounted.host).click());
    const resetBtn = [...remounted.host.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Reset defaults')!;
    act(() => resetBtn.click());
    expect(headers(remounted.host)).toEqual(['Name', 'Owner', 'ITXM', 'Extra']);
    act(() => remounted.root.unmount());
    remounted.host.remove();
  });
});
