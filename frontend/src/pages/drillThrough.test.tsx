import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { forgetListState } from '../hooks/useListState';
import { runVisualQuery } from '../components/charts/dataQueryEngine';

// Issue #677: each number is followed to what it opens, and the two have to agree
(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const me = 'Kim Example';
const account = (id: string, more: object = {}) => ({ id, name: `Customer ${id}`, platform: 'Snow Atlas', isHotCustomer: false, samSupportOwner: 'Someone Else', ...more });
const supportCase = (id: string, more: object = {}) => ({
  id, caseNumber: id, accountId: 'a1', accountName: 'Customer a1', shortDescription: id, assignedUser: me, priority: 'P2', state: 'Open', isActive: true, openedAt: '2026-12-01', ...more,
});
const project = (id: string, status: string, consultant = me) => ({
  id, projectName: id, accountId: 'a1', accountName: 'Customer a1', consultant, status, workType: 'Upgrade', orderReference: '', bookedDate: '2026-12-01', revenue: 0, chargeable: false, invoiced: false,
});
const renewal = (id: string, accountId: string, endDate: string, more: object = {}) => ({
  id, accountId, accountName: `Customer ${accountId}`, endDate, startDate: '2026-01-01', expired: false, noticeServed: false, licenseCount: 1, ...more,
});
const data = {
  accounts: [account('a1', { isHotCustomer: true, samSupportOwner: me }), account('a2', { isHotCustomer: true }), account('a3'), account('a4')],
  accountProducts: [],
  renewals: [renewal('r1', 'a1', '2020-01-01', { expired: true }), renewal('r2', 'a1', '2099-01-01', { noticeServed: true }), renewal('r3', 'a3', '2020-02-01'), renewal('r4', 'a4', '2099-01-01')],
  cases: [supportCase('CS1'), supportCase('CS2', { assignedUser: 'Someone Else' }), supportCase('CLOSED', { isActive: false }), supportCase('VENDOR', { isVendorCase: true }), supportCase('UNMAPPED', { accountId: '', caseSource: 'ServiceNow' })],
  projects: [project('Alpha', 'New'), project('Beta', 'In Progress', 'Someone Else'), project('Done', 'Completed')],
  tasks: [], servers: [], mappings: [], users: [], notes: [], documents: [], contacts: [],
  allCasesLoaded: true,
  loadClosedCases: async () => {},
  resetDemoData: () => {},
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ isAuthenticatedMode: false, currentUserName: me, role: 'Admin', can: () => false }) }));
vi.mock('../api/client', () => ({
  apiJson: () => Promise.resolve([]),
  fetchWithFallback: (_: string, __: string, fallback: unknown) => Promise.resolve({ data: fallback, fromApi: false }),
}));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => {} }) }));
vi.mock('../components/accountHealth', async (original) => ({ ...(await original<object>()), useAccountHealth: () => ({}) }));
vi.mock('../components/MyWork', () => ({ MyWork: () => null }));

const { HomePage } = await import('./HomePage');
const { CasesPage } = await import('./CasesPage');
const { HotCustomersPage } = await import('./HotCustomersPage');
const { ConsultancyPage } = await import('./ConsultancyPage');
const { ReportingPage } = await import('./ReportingPage');

let container: HTMLDivElement;
let root: Root;

beforeEach(() => {
  forgetListState();
  window.localStorage.clear();
  container = document.body.appendChild(document.createElement('div'));
  root = createRoot(container);
});
afterEach(() => {
  act(() => root.unmount());
  container.remove();
});

const render = (page: React.ReactNode, at = '/') =>
  act(async () => root.render(<MemoryRouter key={at} initialEntries={[at]}>{page}</MemoryRouter>));
const tile = (label: string) => [...container.querySelectorAll('.kpi-card')].find((t) => t.querySelector('.kpi-label')!.textContent === label)!;
const count = (el: Element) => Number(el.querySelector('.kpi-value')!.textContent);
const texts = (selector: string) => [...document.querySelectorAll(selector)].map((e) => e.textContent!);

describe.each([['mine'], ['team']])('Home numbers (%s)', (scope) => {
  const follow = async (label: string, page: React.ReactNode) => {
    window.localStorage.setItem('samsync_home_scope:local', scope);
    await render(<HomePage />);
    const link = tile(label);
    const n = count(link);
    expect(link.getAttribute('aria-label')).toContain(` ${n} `);
    expect(link.getAttribute('aria-label')).toMatch(/ — show (it|them)$/);
    await render(page, link.getAttribute('href')!);
    return n;
  };

  it('opens the open cases it counted, whatever the list was set to before', async () => {
    window.localStorage.setItem('samsync_show_vendor_cases:local', '1');
    const n = await follow('Open support cases', <CasesPage />);
    const rows = texts('.data-table')[0];
    expect(container.querySelector('.data-table')!.querySelectorAll('tbody a')).toHaveLength(n);
    expect(rows).not.toMatch(/CLOSED|VENDOR|UNMAPPED/);
    expect(n).toBe(scope === 'mine' ? 1 : 2);
    // The person's own vendor choice is left as it was
    expect(window.localStorage.getItem('samsync_show_vendor_cases:local')).toBe('1');
  });

  it('opens the HOT customers it counted', async () => {
    const n = await follow('HOT escalations', <HotCustomersPage />);
    expect(container.textContent).toContain(`Showing ${n} of 2 HOT customers`);
  });

  it('opens the active projects it counted', async () => {
    const n = await follow('Active projects', <ConsultancyPage />);
    expect(container.querySelectorAll('tbody a[href^="/consultancy/"]')).toHaveLength(n);
    expect(texts('tbody')[0]).not.toContain('Done');
  });

  it('lists the renewals it counted', async () => {
    window.localStorage.setItem('samsync_home_scope:local', scope);
    await render(<HomePage />);
    const button = tile('Renewals to watch') as HTMLButtonElement;
    await act(async () => button.click());
    expect(document.querySelectorAll('[role="dialog"] li')).toHaveLength(count(button));
  });
});

describe('Reporting renewal numbers', () => {
  it('filter the table to exactly what each counted', async () => {
    await render(<ReportingPage />, '/reporting');
    const counted: number[] = [];
    for (const label of ['Expired', 'Due ≤90 days', 'Active', 'Customers']) {
      await act(async () => (tile(label) as HTMLButtonElement).click());
      const rows = container.querySelectorAll('#renewal-details tbody tr').length;
      expect(rows).toBe(count(tile(label)));
      counted.push(rows);
    }
    expect(counted).toEqual([1, 1, 3, 4]);
  });
});

describe('Chart segments', () => {
  it('carry exactly the records they count', () => {
    const bundle = { accounts: data.accounts, cases: data.cases, renewals: data.renewals, projects: data.projects, tasks: [], servers: [] } as never;
    for (const [dataset, groupBy] of [['accounts', 'platform'], ['cases', 'priority'], ['renewals', 'statusBucket'], ['projects', 'status']] as const) {
      const result = runVisualQuery({ id: 'w', title: 'w', visualType: 'bar', dataset, groupBy, aggregation: 'count', span: 4 }, bundle);
      expect(result.records).toHaveLength(result.totalRows);
      for (const p of result.points) expect(p.records).toHaveLength(p.value);
    }
  });
});
