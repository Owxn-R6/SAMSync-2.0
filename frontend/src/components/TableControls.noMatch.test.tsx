import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it } from 'vitest';
import { SortFilterHead } from './TableControls';
import { useTableControls } from './useTableControls';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const columns = [{ key: 'name', label: 'Name', value: (r: string) => r }];

const Table = () => {
  const table = useTableControls(['Alpha'], columns);
  return (
    <table>
      <caption><button id="type" type="button" onClick={() => table.setFilter('name', 'zzz')} /></caption>
      <SortFilterHead table={table} />
    </table>
  );
};

describe('SortFilterHead', () => {
  it('says when the column filters hide every row, and clears them', () => {
    const el = document.createElement('div');
    const root = createRoot(el);
    act(() => root.render(<Table />));
    expect(el.textContent).not.toContain('No rows match');
    act(() => el.querySelector<HTMLButtonElement>('#type')!.click());
    expect(el.textContent).toContain('No rows match');
    act(() => [...el.querySelectorAll('button')].find((b) => b.textContent === 'Clear column filters')!.click());
    expect(el.textContent).not.toContain('No rows match');
    act(() => root.unmount());
  });
});
