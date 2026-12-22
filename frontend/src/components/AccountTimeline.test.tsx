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

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin' }) }));
vi.mock('../api/client', () => ({
  apiJson: async () => [{ id: 'x1', accountId: 'a1', type: 'Meeting', date: '2026-07-01', authorName: 'Sam', summary: 'Met', outcome: '' }],
}));

const { AccountTimeline } = await import('./AccountTimeline');

describe('AccountTimeline', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(async () => {
    container = document.createElement('div');
    root = createRoot(container);
    await act(async () =>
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
    expect(rows()).toBe(62);
    expect(button('Show more')).toBeUndefined();
  });

  it('filters by type and date', () => {
    click('Cases');
    expect(rows()).toBe(2);
    expect(container.textContent).toContain('Meeting logged by Sam');
    click('Cases');
    const from = container.querySelector<HTMLInputElement>('input[type="date"]')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(from, '2026-05-01');
      from.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(rows()).toBe(2);
  });
});
