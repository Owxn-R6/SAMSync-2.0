import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CaseAnalyticsData } from './CaseAnalyticsReport';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const figures: CaseAnalyticsData = {
  from: '2026-01-01',
  to: '2026-03-31',
  previousFrom: '2025-10-02',
  previousTo: '2025-12-31',
  months: [
    { month: '2026-01', opened: 4, closed: 2 },
    { month: '2026-02', opened: 1, closed: 3 },
  ],
  ageing: [{ priority: 'P1', days0To7: 1, days8To30: 0, days31To90: 2, over90: 1, total: 4 }],
  closeByPriority: [{ name: 'P1', closed: 4, medianDays: 2.5 }],
  closeByCategory: [{ name: 'Licensing', closed: 4, medianDays: 2.5 }],
  topCustomers: [{ accountId: 'a1', accountName: 'Contoso', current: 5, previous: 2 }],
};
const fetchMock = vi.fn<(endpoint: string) => Promise<{ data: CaseAnalyticsData; fromApi: boolean }>>(async () => ({
  data: figures,
  fromApi: true,
}));
let canExport = true;

vi.mock('../api/client', () => ({ fetchWithFallback: fetchMock }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({ accounts: [{ id: 'a1', name: 'Contoso' }], cases: [{ assignedUser: 'Sam', category: 'Licensing' }] }),
}));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead', user: { id: 'u1' }, can: () => canExport }) }));

const { CaseAnalyticsReport } = await import('./CaseAnalyticsReport');

describe('CaseAnalyticsReport', () => {
  let container: HTMLDivElement;
  let root: Root;

  const render = async () => {
    await act(async () =>
      root.render(
        <MemoryRouter>
          <CaseAnalyticsReport />
        </MemoryRouter>
      )
    );
  };
  const section = (name: string) => container.querySelector(`section[aria-label="${name}"]`)!;

  beforeEach(() => {
    canExport = true;
    fetchMock.mockClear();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows each section as bars and a table from the server figures', async () => {
    await render();
    expect(fetchMock.mock.calls[0][0]).toMatch(/^\/reports\/case-analytics\?from=\d{4}-\d{2}-01&to=/);

    const volume = section('Cases opened and closed per month');
    expect(volume.querySelectorAll('.ca-row')).toHaveLength(2);
    expect([...volume.querySelectorAll('tbody tr')].map((r) => r.textContent)).toEqual(['2026-0142', '2026-0213']);

    expect(section('Open case ageing by priority').querySelector('tbody tr')!.textContent).toBe('P110214');
    expect(section('Median days to close by category').querySelector('tbody')!.textContent).toBe('Licensing42.5');
    const top = section('Top customers by cases opened');
    expect(top.querySelector('tbody')!.textContent).toBe('Contoso52+3');
    expect(top.textContent).toContain('2025-10-02 to 2025-12-31');
  });

  it('sends the filters to the server', async () => {
    await render();
    const source = container.querySelector<HTMLSelectElement>('select[aria-label="Source"]')!;
    await act(async () => {
      source.value = 'Flexera';
      source.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(fetchMock.mock.lastCall![0]).toContain('source=Flexera');
  });

  it('turns off CSV export without the export permission', async () => {
    canExport = false;
    await render();
    const exports = [...container.querySelectorAll('section button')] as HTMLButtonElement[];
    expect(exports).toHaveLength(5);
    expect(exports.every((b) => b.disabled)).toBe(true);
  });
});
