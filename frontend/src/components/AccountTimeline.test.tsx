import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data = {
  cases: Array.from({ length: 60 }, (_, i) => ({ id: `c${i}`, accountId: 'a1', caseNumber: `CS${i}`, shortDescription: '', openedAt: '2026-01-02' })),
  renewals: [],
  projects: [{ id: 'p1', accountId: 'a1', projectName: 'Upgrade', bookedDate: '2026-06-01', workType: 'Upgrade', status: 'New' }],
  documents: [],
  notes: [],
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));

const { AccountTimeline } = await import('./AccountTimeline');

describe('AccountTimeline', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter>
          <AccountTimeline accountId="a1" hotHistory={[]} onOpenTab={() => undefined} />
        </MemoryRouter>,
      ),
    );
  });
  afterEach(() => act(() => root.unmount()));

  const rows = () => container.querySelectorAll('tbody tr').length;
  const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent?.startsWith(text));
  const click = (text: string) => act(() => button(text)!.click());

  it('shows 50, then the rest with Show more', () => {
    expect(rows()).toBe(50);
    click('Show more');
    expect(rows()).toBe(61);
    expect(button('Show more')).toBeUndefined();
  });

  it('filters by type and date', () => {
    click('Cases');
    expect(rows()).toBe(1);
    click('Cases');
    const from = container.querySelector<HTMLInputElement>('input[type="date"]')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(from, '2026-05-01');
      from.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(rows()).toBe(1);
  });
});
