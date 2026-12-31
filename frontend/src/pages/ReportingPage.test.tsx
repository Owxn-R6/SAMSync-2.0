// @vitest-environment jsdom
import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { Link, MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption } from '../components/chooseOption';
import { localDate } from '../utils/localDate';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// The page's own local dates: a UTC date is yesterday or tomorrow around midnight
const today = localDate();
const addDays = (days: number) => localDate(new Date(Date.now() + days * 86_400_000));

const data = {
  accounts: [
    { id: 'a1', name: 'Contoso', customerType: 'Platform', platform: 'SAM', platformLocation: 'Cloud', accountManager: '', itxmSpecialist: '' },
    { id: 'a2', name: 'Fabrikam', customerType: 'Platform', platform: 'Snow', platformLocation: 'Cloud', accountManager: '', itxmSpecialist: '' },
    { id: 'a3', name: 'Northwind', customerType: 'Platform', platform: 'Flexera', platformLocation: 'On-prem', accountManager: '', itxmSpecialist: '' },
    // Has left, so isn't counted
    { id: 'a4', name: 'Gone Co', customerType: 'Platform', platform: 'SAM', platformLocation: 'Cloud', accountManager: '', itxmSpecialist: '', isRetired: true },
  ],
  accountProducts: [
    { id: 'p1', accountId: 'a1', productName: 'Snow License Manager' },
    { id: 'p2', accountId: 'a2', productName: 'Flexera One' },
    { id: 'p3', accountId: 'a3', productName: 'ServiceNow SAM' },
  ],
  renewals: [
    { id: 'r1', accountId: 'a1', startDate: '2026-01-01', endDate: addDays(20), billingSchedule: 'Annual', dealLength: '1 year', licenseCount: 250, expired: false },
    { id: 'r2', accountId: 'a2', startDate: '2025-01-01', endDate: addDays(180), billingSchedule: 'Quarterly', dealLength: '3 years', licenseCount: 1200, expired: false },
    { id: 'r3', accountId: 'a3', startDate: '2024-01-01', endDate: today, billingSchedule: 'Annual', dealLength: '1 year', licenseCount: 50, expired: true },
    // Contoso's own Microsoft licences, which Snow Atlas read
    { id: 'r4', accountId: 'a1', startDate: '2026-01-01', endDate: addDays(5), billingSchedule: 'Annual', dealLength: '1 year', licenseCount: 7000, expired: false, fromConnector: true },
    // Gone Co has left, so its old contract isn't in the chart either
    { id: 'r5', accountId: 'a4', startDate: '2024-01-01', endDate: addDays(-30), billingSchedule: 'Annual', dealLength: '1 year', licenseCount: 9, expired: false },
  ],
  cases: [],
};

let perms = new Set<string>(['reporting:export', 'escalations:read', 'consultancy:finance']);
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead', user: { id: 'u1' }, can: (p: string) => perms.has(p) }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../api/client', () => ({
  apiJson: () => Promise.resolve([]),
  fetchWithFallback: () => Promise.resolve({ data: null }),
}));

const { ReportingPage } = await import('./ReportingPage');

describe('ReportingPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  const render = async (url = '/reporting') => {
    await act(async () =>
      root.render(
        <main>
          <MemoryRouter initialEntries={[url]}>
            <ReportingPage />
          </MemoryRouter>
        </main>
      )
    );
  };

  beforeEach(() => {
    perms = new Set(['reporting:export', 'escalations:read', 'consultancy:finance']);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('follows a ?tab= link while open, and keeps the tab on a plain link', async () => {
    await act(async () =>
      root.render(
        <MemoryRouter initialEntries={['/reporting']}>
          <Link to="/reporting?tab=cases">to cases</Link>
          <Link to="/reporting">plain</Link>
          <ReportingPage />
        </MemoryRouter>
      )
    );
    const selected = () => container.querySelector('[role="tab"][aria-selected="true"]')!.textContent;
    const follow = (text: string) =>
      act(async () => [...container.querySelectorAll('a')].find((a) => a.textContent === text)!.click());
    await follow('to cases');
    expect(selected()).toBe('Case analytics');
    await follow('plain');
    expect(selected()).toBe('Case analytics');
  });

  it('separates key metrics, filters, and detailed results on Renewals', async () => {
    await render();
    const summary = container.querySelector('section[aria-label="Renewal summary"]')!;
    const filters = container.querySelector('section[aria-label="Renewal filters"]')!;
    const details = container.querySelector('section[aria-label="Renewal details"]')!;

    expect(summary).not.toBeNull();
    expect(filters).not.toBeNull();
    expect(details).not.toBeNull();

    const kpis = [...summary.querySelectorAll('.kpi-card')].map((el) => el.textContent);
    expect(kpis).toEqual(['Customers3 — show them', 'Active2 — show them', 'Due ≤90 days1 — show it', 'Expired1 — show it']);
    expect(details.querySelector('.table-wrap table.data-table')).not.toBeNull();
    // Only Gone Co's contract is overdue, and they've left
    expect(summary.textContent).toContain('Renewals by Time Horizon');
    expect(summary.textContent).not.toContain('Overdue');
  });

  it('leaves out licences a connector read until asked for', async () => {
    await render();
    const contoso = () => [...container.querySelectorAll('#renewal-details tbody tr')].find((r) => r.textContent!.includes('Contoso'))!.textContent;
    expect(contoso()).not.toMatch(/7,?250/);
    await act(async () => container.querySelector<HTMLInputElement>('#with-licences')!.click());
    expect(contoso()).toMatch(/7,?250/);
  });

  it('preserves filtering, sorting, and role gating', async () => {
    perms = new Set();
    await render();

    // Escalations tab hidden and Export disabled without permissions
    const tabs = [...container.querySelectorAll('[role="tab"]')].map((t) => t.textContent);
    expect(tabs).toEqual(['Renewals', 'Case analytics', 'Report Designer']);
    const exportBtn = [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('Export CSV')) as HTMLButtonElement;
    expect(exportBtn.disabled).toBe(true);

    // Filter by search
    const search = container.querySelector<HTMLInputElement>('input[aria-label="Filter report by customer or product"]')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(search, 'Flexera');
      search.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(container.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(container.querySelector('tbody tr')?.textContent).toContain('Fabrikam');

    // Clear filters, then filter by Expired status
    await act(async () => {
      ([...container.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters') as HTMLButtonElement).click();
    });
    expect(container.querySelectorAll('tbody tr')).toHaveLength(3);

    const status = container.querySelector('input[aria-label="Filter by renewal status"]')!;
    await act(async () => chooseOption(status, 'Expired'));
    expect(container.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(container.querySelector('tbody tr')?.textContent).toContain('Northwind');

    // Clear filters and sort by Customer Name descending
    await act(async () => {
      ([...container.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters') as HTMLButtonElement).click();
    });
    const sortCustomer = container.querySelector<HTMLButtonElement>('button[title="Sort by Customer Name"]')!;
    await act(async () => sortCustomer.click());
    expect([...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent)).toEqual(['Contoso', 'Fabrikam', 'Northwind']);
    await act(async () => sortCustomer.click());
    expect([...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent)).toEqual(['Northwind', 'Fabrikam', 'Contoso']);
  });

  it('passes axe WCAG 2.1 AA checks across the reporting page', async () => {
    await render();
    const results = await axe.run(container, {
      runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' ')}`)).toEqual([]);
  });
});
