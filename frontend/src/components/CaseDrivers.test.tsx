import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const drivers = {
  month: '2026-03',
  thisMonth: 4,
  average: 1.3333,
  spike: true,
  spikePercent: 150,
  spikeMinCases: 3,
  rows: [
    { kind: 'Category', id: 'Licensing', name: 'Licensing', thisMonth: 4, average: 1, spike: true, cases: [{ id: 'c1', caseNumber: 'CS1', accountName: 'Contoso', shortDescription: 'Agent offline' }] },
    { kind: 'Customer', id: 'a1', name: 'Contoso', thisMonth: 4, average: 1, spike: true, cases: [] },
  ],
};
const fetchMock = vi.fn<(endpoint: string) => Promise<{ data: { drivers: unknown }; fromApi: boolean }>>(async () => ({ data: { drivers }, fromApi: true }));
vi.mock('../api/client', () => ({ fetchWithFallback: fetchMock }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Support' }) }));

const { CaseDriversCard } = await import('./CaseDrivers');

describe('CaseDriversCard', () => {
  let container: HTMLDivElement;
  let root: Root;
  const render = async () => {
    await act(async () => root.render(<MemoryRouter><CaseDriversCard accountId="a1" /></MemoryRouter>));
  };
  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it("asks for one customer's figures, flags the spike and lists the cases with links", async () => {
    await render();
    expect(fetchMock.mock.calls[0][0]).toBe('/reports/case-analytics?accountId=a1');
    expect(container.textContent).toContain('4 cases so far in March 2026, against 1.3 a month');
    expect(container.textContent).toContain('Spike');
    expect(container.textContent).not.toContain('Customer: ');
    await act(async () => container.querySelector<HTMLButtonElement>('button')!.click());
    expect(document.querySelector('a[href="/cases/c1"]')?.textContent).toContain('Agent offline');
    expect((await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })).violations).toEqual([]);
  });

  it('says so when the figures cannot be read', async () => {
    fetchMock.mockRejectedValueOnce(new Error('down'));
    await render();
    expect(container.textContent).toContain("Case drivers can't be read right now.");
  });
});
