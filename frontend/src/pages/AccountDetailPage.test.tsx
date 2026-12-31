import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, Route, Routes, useLocation, useNavigate, useNavigationType } from 'react-router-dom';
import { expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const account = {
  id: 'a1', name: 'Acme', customerType: 'Platform', platform: '', platformLocation: '', isManagedService: true, deviceCount: 100,
  isHotCustomer: true, hotEscalationLevel: 'Level 2', hotSince: '2026-11-01', hotReason: 'Outage', samSupportOwner: 'Ana', intelligenceAnalyst: 'Bob',
  l3Escalation: '', itxmSpecialist: 'Zed', accountManager: 'Mo', billingSchedule: 'Annual', vendors: 'MS', includeAmsInReports: true,
  enableTier2Uploads: false, archiveMachines: false, saasReporting: true, isRetired: false,
};
const data = {
  accounts: [account],
  contacts: [{ id: 'k1', accountId: 'a1', fullName: 'Kim', email: 'k@x', applicationUsername: 'kim', applicationRole: 'User', accountPermission: 'User', inviteDate: '2026-01-01', lastActivityDate: '2026-01-01', flagOnHealthcheck: false, isLeadContact: true }],
  accountProducts: [{ id: 'p1', accountId: 'a1', accountName: 'Acme', productName: 'Prod', productSet: 'Set', productVendor: 'V', orderReference: 'O1', schedule: 'Annual', passedAggregationTest: true, passedPortalTest: false, testingNote: '' }],
  renewals: [{ id: 'r1', accountId: 'a1', accountName: 'Acme', billingSchedule: 'Annual', dealLength: '1 Year', startDate: '2026-01-01', endDate: '2027-01-01', licenseCount: 50, expired: false, noticeServed: true, note: 'n', applicableProductIds: ['p1'], productAllocations: [{ productId: 'p1', licenseCount: 20 }], ownerName: 'Ow', nextAction: 'Call', nextActionDue: '2026-01-05', outcome: 'At risk' }],
  projects: [{ id: 'j1', accountId: 'a1', projectName: 'Proj', workType: 'Upgrade', consultant: 'C', status: 'New', bookedDate: '2026-02-01', chargeable: true }],
  documents: [{ id: 'd1', accountId: 'a1', documentName: 'Doc', format: 'PDF', projectName: 'Proj', consultant: 'C', status: 'Final', documentDate: '2026-03-01' }],
  cases: [
    { id: 'c1', accountId: 'a1', caseNumber: 'CS1', shortDescription: 'x', isActive: true, priority: '2 - High', openedAt: '2026-01-01', state: 'Open' },
    { id: 'c2', accountId: 'a1', caseNumber: 'CS2', shortDescription: 'y', isActive: false, priority: '4 - Low', openedAt: '2026-01-02', state: 'Closed' },
  ],
  notes: [{ id: 'n1', entityType: 'Account', entityId: 'a1', text: 'hello', authorName: 'A', createdAt: '2026-01-01', attachments: [] }],
  users: [{ id: 'u1', fullName: 'User One' }],
  servers: [] as unknown[],
  loadClosedCases: vi.fn(async () => undefined),
  loadServers: vi.fn(async () => undefined),
  updateAccount: vi.fn(), setAccountRetired: vi.fn(), deleteAccount: vi.fn(), upsertContact: vi.fn(), addAccountProduct: vi.fn(), upsertRenewal: vi.fn(), addNote: vi.fn(), deleteNote: vi.fn(),
};
const roleState = { role: 'Admin', denied: [] as string[] };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: roleState.role, can: (p: string) => !roleState.denied.includes(p) }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
// Issue #552: tested on its own (ContractHoursCard.test.tsx); this page's apiJson answers [] to everything
vi.mock('../components/ContractHoursCard', () => ({ ContractHoursCard: () => null }));
vi.mock('./account/PersonalData', () => ({
  AccountPersonalData: ({ accountId }: { accountId: string }) => <div data-testid="account-personal-data">Personal data for {accountId}</div>,
  ContactPersonalData: () => null,
}));
vi.mock('../api/client', async (orig) => ({
  ...(await orig()),
  apiJson: async () => [],
  fetchWithFallback: async (endpoint: string, _r: string, fallback: unknown) => ({
    fromApi: true,
    data: endpoint.includes('hot-history') ? [{ id: 'h1', accountId: 'a1', startedAt: '2026-11-01', reason: 'Outage' }]
      : endpoint.includes('field-lists') ? [{ id: '1', name: 'Ana' }, { id: '2', name: 'Zed' }]
      : endpoint.includes('catalog') ? [{ productName: 'Prod', productSet: 'Set', productVendor: 'V' }]
      : fallback,
  }),
}));
vi.spyOn(Date, 'now').mockReturnValue(1);

const { AccountDetailPage } = await import('./AccountDetailPage');
// Tabs and drawers load on first use: fetched up front so one act() is enough to show them
await Promise.all(Object.values(import.meta.glob([
  './account/*{Tab,Drawer}.tsx', '../components/{AccountTimeline,AccountPlanCard,SavingsLedger,VendorAudits,AccountPlaybooksCard}.tsx',
])).map((load) => load()));

/** Clicks through every tab and drawer, returning the page's HTML after each step. */
async function snapshots(Page: React.FC) {
  const el = document.createElement('div');
  document.body.appendChild(el);
  const root = createRoot(el);
  await act(async () => root.render(<MemoryRouter initialEntries={['/accounts/a1']}><Routes><Route path="/accounts/:id" element={<Page />} /></Routes></MemoryRouter>));
  const shots: string[] = [el.innerHTML.replace(/:r[0-9a-z]+:/g, ":id:")];
  const click = async (pred: (b: HTMLElement) => boolean) => {
    const b = [...el.querySelectorAll<HTMLElement>('button, input[type=checkbox]')].find(pred);
    if (!b) throw new Error(`nothing matches ${pred.toString()}`);
    await act(async () => b.click());
    shots.push(el.innerHTML.replace(/:r[0-9a-z]+:/g, ":id:"));
  };
  const tab = (t: string) => click((b) => b.classList.contains('tab-btn') && b.textContent!.startsWith(t));
  for (const t of ['Renewals', 'Products', 'Consultancy', 'Intelligence', 'Snow Atlas', 'Snow SLM', 'Documents', 'Cases', 'HOT', 'Timeline', 'Summary']) await tab(t);
  await tab('Cases');
  await click((b) => /closed case/.test(b.textContent ?? ""));
  await tab('Products');
  await tab('Cases');
  await tab('Renewals');
  await click((b) => b.textContent!.includes('New Customer Renewal'));
  await click((b) => b.parentElement?.textContent?.includes('Prod') === true && (b as HTMLInputElement).type === 'checkbox');
  await click((b) => b.textContent === 'Cancel');
  await click((b) => b.textContent!.includes('Edit'));
  await click((b) => b.getAttribute('aria-label') === 'Close');
  await tab('Products');
  await click((b) => b.title === 'Sort by Product');
  await tab('Summary');
  await tab('Products');
  await click((b) => b.textContent!.includes('New Customer Product'));
  await click((b) => b.textContent === 'Cancel');
  await tab('Summary');
  await click((b) => b.textContent!.includes('Kim'));
  await click((b) => b.textContent === 'Cancel');
  await click((b) => b.parentElement?.textContent?.includes('Is HOT Customer') === true);
  act(() => root.unmount());
  el.remove();
  return shots;
}

it('opens every tab and drawer', async () => {
  const shots = await snapshots(AccountDetailPage);
  const joined = shots.join('');
  for (const text of ['Customer Information', 'Per-Product License Allocations', 'Renewal Coverage', 'Consultancy Projects', 'Intelligence notes', 'Healthchecks', 'CS2', 'HOT history', 'Edit Customer Renewal', 'New Customer Renewal', 'Licence count for Prod', 'Add Customer Product', 'Edit Contact'])
    expect(joined).toContain(text);
  expect(data.loadClosedCases).toHaveBeenCalledWith('a1');
  expect(data.loadServers).toHaveBeenCalled(); // the server alert banner needs them
  expect(joined).not.toContain('set by hand');
  expect(joined).not.toContain('CJT Contact');
});

it('notes an account manager set by hand and shows the CJT contact', async () => {
  Object.assign(account, { accountManagerSetLocallyAt: '2026-12-22T10:00:00Z', cjtContact: 'Jordan Lee' });
  const summary = (await snapshots(AccountDetailPage)).pop()!;
  expect(summary).toContain('(set by hand)');
  expect(summary).toContain('CJT Contact');
  expect(summary).toContain('value="Jordan Lee"');
});

it('says where the device count came from and marks Snow Atlas licence products (issue #435)', async () => {
  Object.assign(account, { deviceCount: 1240, deviceCountSource: 'SnowAtlas', deviceCountSetAt: '2026-12-23T09:00:00Z' });
  Object.assign(data.accountProducts[0], { source: 'SnowAtlas', endedAt: '2026-12-20T09:00:00Z' });
  const joined = (await snapshots(AccountDetailPage)).join('');
  expect(joined).toContain('from Snow Atlas, ');
  expect(joined).toContain('(Snow Atlas licence)');
  expect(joined).toContain('Ended ');
});

it('hides personal data by default until Data Privacy is selected (issue #601)', async () => {
  roleState.role = 'Admin';
  data.accounts = [account, { ...account, id: 'a2', name: 'Beta' }];
  const el = document.createElement('div');
  document.body.appendChild(el);
  const root = createRoot(el);
  let goToAccount!: (path: string) => void;
  const NavBridge = () => {
    goToAccount = useNavigate();
    return null;
  };
  await act(async () =>
    root.render(
      <MemoryRouter initialEntries={['/accounts/a1']}>
        <NavBridge />
        <Routes>
          <Route path="/accounts/:id" element={<AccountDetailPage />} />
        </Routes>
      </MemoryRouter>
    )
  );
  const moreBtn = () => el.querySelector<HTMLButtonElement>('button[aria-haspopup="menu"]')!;
  // Opens More if it is shut, and returns the Data Privacy item in it
  const privacyBtn = () => {
    if (moreBtn().getAttribute('aria-expanded') === 'false') act(() => moreBtn().click());
    return [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Data Privacy');
  };

  expect(privacyBtn()?.getAttribute('aria-checked')).toBe('false');
  expect(el.querySelector('[data-testid="account-personal-data"]')).toBeNull();

  await act(async () => privacyBtn()!.click());
  expect(privacyBtn()?.getAttribute('aria-checked')).toBe('true');
  expect(el.querySelector('[data-testid="account-personal-data"]')?.textContent).toBe('Personal data for a1');

  await act(async () => privacyBtn()!.click());
  expect(privacyBtn()?.getAttribute('aria-checked')).toBe('false');
  expect(el.querySelector('[data-testid="account-personal-data"]')).toBeNull();

  // Re-open, then navigate to another account inside the same component instance: must reset to hidden
  await act(async () => privacyBtn()!.click());
  expect(el.querySelector('[data-testid="account-personal-data"]')).not.toBeNull();
  await act(async () => goToAccount('/accounts/a2'));
  expect(privacyBtn()?.getAttribute('aria-checked')).toBe('false');
  expect(el.querySelector('[data-testid="account-personal-data"]')).toBeNull();

  // Non-Admin roles do not see the Data Privacy button
  roleState.role = 'Lead';
  act(() => root.unmount());
  const root2 = createRoot(el);
  await act(async () =>
    root2.render(
      <MemoryRouter initialEntries={['/accounts/a1']}>
        <Routes>
          <Route path="/accounts/:id" element={<AccountDetailPage />} />
        </Routes>
      </MemoryRouter>
    )
  );
  expect(privacyBtn()).toBeUndefined();
  expect(el.querySelector('[data-testid="account-personal-data"]')).toBeNull();

  roleState.role = 'Admin';
  data.accounts = [account];
  act(() => root2.unmount());
  el.remove();
});

it('shows the server health alert banner when a Dedicated or shared SPE server serving the account alerts', async () => {
  const el = document.createElement('div');
  document.body.appendChild(el);
  const speAcc = { ...account, id: 'a-spe', name: 'SPE Customer', platform: 'SPE', platformLocation: '2' };
  data.accounts = [speAcc];
  data.servers = [
    {
      id: 'srv-spe2',
      serverName: 'SC-SPE2-WEB01',
      accountId: '',
      accountName: '',
      owner: 'Softcat Owned',
      purpose: 'SLM',
      hostingType: 'SPE',
      speEnvironment: '2',
      applicationVersion: '9.35.0',
      operatingSystem: 'Windows Server 2022',
      cpuSpec: '16 vCPU',
      ramGb: 64,
      diskStorageSummary: '',
      backupMethod: 'Druva',
      backupFrequency: '',
      backupRetentionPeriod: '',
      hardwareSpecStatus: 'Green',
      hardwareSpecComment: '',
      applicationVersionStatus: 'Green',
      applicationVersionComment: '',
      cpuUsagePercent: 25,
      ramUsageGb: 16,
      drives: [],
      services: [{ serviceName: 'SnowLicenseManagerWeb', status: 'Stopped' }],
      automations: [],
      monitorRag: 'Red',
      lastTelemetryAt: new Date(1).toISOString(),
    },
  ];

  const root = createRoot(el);
  await act(async () =>
    root.render(
      <MemoryRouter initialEntries={['/accounts/a-spe']}>
        <Routes>
          <Route path="/accounts/:id" element={<AccountDetailPage />} />
        </Routes>
      </MemoryRouter>
    )
  );
  const banner = el.querySelector('[data-testid="account-server-alert-banner"]');
  expect(banner).not.toBeNull();
  expect(banner?.textContent).toContain('SC-SPE2-WEB01');
  expect(banner?.textContent).toContain('Shared SPE 2');
  expect(banner?.textContent).toContain('Service SnowLicenseManagerWeb: Stopped');
  act(() => root.unmount());

  // Healthy server produces no alert banner
  data.servers = [];
  const root2 = createRoot(el);
  await act(async () =>
    root2.render(
      <MemoryRouter initialEntries={['/accounts/a-spe']}>
        <Routes>
          <Route path="/accounts/:id" element={<AccountDetailPage />} />
        </Routes>
      </MemoryRouter>
    )
  );
  expect(el.querySelector('[data-testid="account-server-alert-banner"]')).toBeNull();
  act(() => root2.unmount());

  data.accounts = [account];
  data.servers = [];
  el.remove();
});

it('shows just the dates of a renewal with no deal length', async () => {
  const all = data.renewals;
  data.renewals = [{ ...all[0]!, dealLength: '' }];
  const el = document.createElement('div');
  const root = createRoot(el);
  await act(async () => root.render(<MemoryRouter initialEntries={['/accounts/a1?tab=renewals']}><Routes><Route path="/accounts/:id" element={<AccountDetailPage />} /></Routes></MemoryRouter>));
  expect(el.textContent).toContain('2026');
  expect(el.textContent).not.toContain('(Annual)');
  act(() => root.unmount());
  data.renewals = all;
});

it('opens any tab, or the form a link asks for (ORBIT\'s search bar)', async () => {
  const show = async (url: string) => {
    const el = document.createElement('div');
    const root = createRoot(el);
    await act(async () => root.render(<MemoryRouter initialEntries={[url]}><Routes><Route path="/accounts/:id" element={<AccountDetailPage />} /></Routes></MemoryRouter>));
    const seen = { tab: el.querySelector('.tab-btn.active')?.textContent, text: el.textContent ?? '' };
    act(() => root.unmount());
    return seen;
  };
  expect((await show('/accounts/a1?tab=cases')).tab).toContain('Cases');
  expect((await show('/accounts/a1?tab=nonsense')).tab).toBe('Summary');
  expect((await show('/accounts/a1?new=contact')).text).toContain('New Contact');
  expect(await show('/accounts/a1?new=renewal')).toMatchObject({ tab: 'Renewals (1)', text: expect.stringContaining('Save Renewal') as string });
  expect((await show('/accounts/a1?new=product')).text).toContain('Add Customer Product');
  expect(data.upsertContact).not.toHaveBeenCalled();
});

async function mount(url: string) {
  const el = document.createElement('div');
  document.body.appendChild(el);
  const root = createRoot(el);
  const where = { search: '', type: '' };
  const Probe = () => {
    where.search = useLocation().search;
    where.type = useNavigationType();
    return null;
  };
  await act(async () => root.render(<MemoryRouter initialEntries={[url]}><Probe /><Routes><Route path="/accounts/:id" element={<AccountDetailPage />} /></Routes></MemoryRouter>));
  const click = (text: string) => act(async () => [...el.querySelectorAll<HTMLElement>('button')].find((b) => b.textContent!.trim().startsWith(text))!.click());
  const done = () => {
    act(() => root.unmount());
    el.remove();
  };
  return { el, where, click, done };
}

it('keeps the tab in the address without adding history, including after a ?new= link', async () => {
  const page = await mount('/accounts/a1');
  expect(page.where.search).toBe('');
  await page.click('Snow SLM');
  expect(page.where).toEqual({ search: '?tab=snowslm', type: 'REPLACE' });
  expect(page.el.querySelector('section[aria-label="Snow License Manager"]')).not.toBeNull();
  await page.click('Summary');
  expect(page.where.search).toBe('?tab=summary');
  page.done();

  const linked = await mount('/accounts/a1?new=renewal');
  expect(linked.where.search).toBe('?tab=renewals');
  linked.done();
});

it('offers New project and New document to people who can create them', async () => {
  const hrefs = async (tab: string) => {
    const page = await mount(`/accounts/a1?tab=${tab}`);
    const found = [...page.el.querySelectorAll('a.btn-primary')].map((a) => `${a.textContent!.trim()} ${a.getAttribute('href')}`);
    page.done();
    return found;
  };
  expect(await hrefs('consultancy')).toEqual(['New project /consultancy?new=1&account=a1']);
  expect(await hrefs('documents')).toEqual(['New document /documents?new=1&account=a1']);
  roleState.denied = ['consultancy:write', 'documents:write'];
  expect(await hrefs('consultancy')).toEqual([]);
  expect(await hrefs('documents')).toEqual([]);
  roleState.denied = [];
});

it('keeps Save and Discard out and puts the rest in an accessible More menu', async () => {
  const page = await mount('/accounts/a1');
  const bar = () => page.el.querySelector('.record-command-bar')!.textContent;
  expect(bar()).toContain('Save');
  expect(bar()).toContain('Discard');
  expect(bar()).not.toContain('Delete');
  const more = page.el.querySelector<HTMLButtonElement>('button[aria-haspopup="menu"]')!;
  expect(more.getAttribute('aria-expanded')).toBe('false');
  await page.click('More');
  expect(more.getAttribute('aria-expanded')).toBe('true');
  const items = [...page.el.querySelectorAll<HTMLButtonElement>('[role="menu"] button')];
  expect(items.map((b) => b.textContent!.trim())).toEqual(['Email draft', 'Retire', 'Data Privacy', 'Delete']);
  expect(items[3].classList.contains('btn-danger')).toBe(true);
  const key = (k: string) => act(() => void document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true })));
  expect(document.activeElement).toBe(items[0]);
  key('ArrowUp');
  expect(document.activeElement).toBe(items[3]);
  key('Escape');
  expect(page.el.querySelector('[role="menu"]')).toBeNull();
  expect(document.activeElement).toBe(more);
  await page.click('More');
  await page.click('Delete');
  expect(page.el.querySelector('[role="menu"]')).toBeNull();
  expect(data.deleteAccount).not.toHaveBeenCalled();
  expect(page.el.textContent).toContain('Delete Acme');
  page.done();
});

it('shows managed service read-only, following the SAM Intelligence product (issue #740)', async () => {
  const page = await mount('/accounts/a1');
  const tick = [...page.el.querySelectorAll('label')].find((l) => l.textContent!.trim() === 'Is Managed Service')!.querySelector('input')!;
  expect(tick.disabled).toBe(true);
  expect(page.el.textContent).toContain("Follows the customer's SAM Intelligence product");
  await page.click('Go to Products');
  expect(page.where.search).toBe('?tab=products');
  page.done();
});
