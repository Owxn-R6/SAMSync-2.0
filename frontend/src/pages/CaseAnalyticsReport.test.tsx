import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CaseAnalyticsData } from './CaseAnalyticsReport';
import { chooseOption } from '../components/chooseOption';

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
  ageing: [{ name: 'P1', days0To7: 1, days8To30: 0, days31To90: 2, over90: 1, total: 4 }],
  ageingByOwner: [{ name: 'Sam', days0To7: 1, days8To30: 0, days31To90: 2, over90: 1, total: 4 }],
  vendor: [{ source: 'Flexera', closed: 0, medianDays: 0, open: 2, medianOpenDays: 12 }],
  categoryTrend: [{ id: 'Licensing', name: 'Licensing', counts: [4, 1], total: 5 }],
  customerMonthly: [
    { id: 'a1', name: 'Contoso', counts: [3, 1], total: 4 },
    { id: 'a2', name: 'Fabrikam', counts: [1, 0], total: 1 },
  ],
  productTrend: [{ id: 'Snow Atlas', name: 'Snow Atlas', counts: [2, 0], total: 2 }],
  caseProducts: { c1: 'Snow Atlas' },
  drivers: {
    month: '2026-03',
    thisMonth: 4,
    average: 1,
    spike: true,
    spikePercent: 150,
    spikeMinCases: 3,
    rows: [
      { kind: 'Customer', id: 'a1', name: 'Contoso', thisMonth: 4, average: 1, spike: true, cases: [{ id: 'c1', caseNumber: 'CS1', accountName: 'Contoso', shortDescription: 'Agent offline' }] },
      { kind: 'Category', id: 'Licensing', name: 'Licensing', thisMonth: 0, average: 2, spike: false, cases: [] },
    ],
  },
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
const cases: object[] = [{ assignedUser: 'Sam', category: 'Licensing' }];
const loadClosedCases = vi.fn(async () => {});
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({ accounts: [{ id: 'a1', name: 'Contoso' }], cases, loadClosedCases, allCasesLoaded: true }),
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

  it('shows owner ageing, vendor turnaround, category trend and searchable customer volume', async () => {
    await render();
    const body = (name: string) => section(name).querySelector('tbody')!.textContent;
    expect(body('Open case ageing by owner')).toBe('Sam10214');
    expect(body('Vendor case turnaround')).toBe('Flexera0—212');
    expect(body('Cases opened by category per month')).toBe('Licensing415');

    const name = 'Cases opened per customer per month';
    const search = section(name).querySelector<HTMLInputElement>('input[type="search"]')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(search, 'fab');
      search.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(body(name)).toBe('Fabrikam101');
  });

  it('sends the filters to the server', async () => {
    await render();
    const source = container.querySelector('input[aria-label="Source"]')!;
    await act(async () => chooseOption(source, 'Flexera'));
    expect(fetchMock.mock.lastCall![0]).toContain('source=Flexera');
  });

  it('turns off CSV export without the export permission', async () => {
    canExport = false;
    await render();
    const exports = [...container.querySelectorAll<HTMLButtonElement>('section button')].filter((b) => b.textContent?.includes('Export CSV'));
    expect(exports).toHaveLength(11);
    expect(exports.every((b) => b.disabled)).toBe(true);
  });

  it('separates summary, filters, and scrollable result tables and passes axe', async () => {
    await render();
    const summary = container.querySelector('[role="region"][aria-label="Case analytics summary"]')!;
    const filters = container.querySelector('[role="region"][aria-label="Case analytics filters"]')!;
    const details = container.querySelector('[role="region"][aria-label="Case analytics details"]')!;

    expect(summary).not.toBeNull();
    expect(filters).not.toBeNull();
    expect(details).not.toBeNull();
    expect([...summary.querySelectorAll('.kpi-card')].map((el) => el.textContent)).toEqual([
      'Opened in period5',
      'Closed in period5',
      'Open now4',
      'Open > 90 days1',
    ]);
    // Every data table is wrapped in a responsive scroll container
    const tables = [...details.querySelectorAll('table.data-table')];
    expect(tables.length).toBeGreaterThan(0);
    expect(tables.every((t) => t.closest('.table-wrap') !== null)).toBe(true);

    const results = await axe.run(container, {
      runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' ')}`)).toEqual([]);
  });

  it('opens exactly the cases a figure counted', async () => {
    const base = { accountId: 'a1', accountName: 'Contoso', assignedUser: 'Sam', category: 'Licensing', priority: 'P1', shortDescription: 'x', isVendorCase: false };
    cases.splice(0, cases.length,
      { ...base, id: '1', caseNumber: 'IN', openedAt: '2026-02-01', isActive: true },
      { ...base, id: '2', caseNumber: 'BEFORE', openedAt: '2025-11-01', closedAt: '2026-01-05', isActive: false });
    await render();
    const press = async (name: string) => {
      await act(async () => container.querySelector<HTMLButtonElement>(`button[aria-label="${name}"]`)!.click());
      const listed = [...container.querySelectorAll('[role="dialog"] li')].map((li) => li.textContent!.split(',')[0]);
      await act(async () => container.querySelector<HTMLButtonElement>('[role="dialog"] button[aria-label="Close"]')!.click());
      return listed;
    };
    expect(await press('5 cases opened in the period — show them')).toEqual(['IN']);
    expect(await press('4 open cases — show them')).toEqual(['IN']);
    expect(await press('2 cases opened for Contoso in the previous period — show them')).toEqual(['BEFORE']);
    expect(loadClosedCases).toHaveBeenCalled();
    cases.splice(0, cases.length, { assignedUser: 'Sam', category: 'Licensing' });
  });
});
