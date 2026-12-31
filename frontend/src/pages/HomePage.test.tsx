import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data = {
  accounts: [
    { id: 'a1', name: 'Contoso', isHotCustomer: true, samSupportOwner: 'Kim Example' },
    { id: 'a2', name: 'Fabrikam', isHotCustomer: false },
    { id: 'a3', name: 'Quiet Co', isHotCustomer: false },
    { id: 'a4', name: 'Gone Co', isHotCustomer: false, isRetired: true },
  ],
  renewals: [
    { id: 'r1', accountId: 'a1', accountName: 'Old Co', endDate: '2020-01-01', expired: true, noticeServed: false, licenseCount: 10 },
    { id: 'r2', accountId: 'a1', accountName: 'Soon Co', endDate: '2099-01-01', expired: false, noticeServed: true, licenseCount: 20 },
    // Issue #136: one overdue follow-up, and one on a renewal that's settled
    { id: 'r3', accountId: 'a1', accountName: 'Chase Co', endDate: '2099-01-01', licenseCount: 5, nextAction: 'Send quote', nextActionDue: '2020-06-01', ownerName: 'Rita', outcome: 'At risk' },
    { id: 'r4', accountId: 'a1', accountName: 'Done Co', endDate: '2099-01-01', licenseCount: 5, nextAction: 'Nothing to do', nextActionDue: '2020-06-01', outcome: 'Renewed' },
    { id: 'r5', accountId: 'a4', accountName: 'Gone Co', endDate: '2020-01-01', expired: true, noticeServed: false, licenseCount: 5 },
  ],
  projects: [
    { id: 'p1', projectName: 'Upgrade project', accountName: 'Contoso', workType: 'Upgrade', consultant: 'Kim Example', status: 'In Progress' },
    { id: 'p2', projectName: 'Finished project', accountName: 'Contoso', workType: 'Scoping', consultant: 'Kim Example', status: 'Completed' },
  ],
  cases: Array.from({ length: 8 }, (_, i) => ({
    id: `c${i}`,
    caseNumber: `CS00${i}`,
    shortDescription: `Case ${i}`,
    accountName: 'Contoso',
    assignedUser: i === 0 ? 'Someone Else' : 'Kim Example',
    priority: i === 7 ? '1 - Critical' : 'P2',
    isActive: true,
    openedAt: `2026-12-0${i + 1}`,
  })).concat([
    // A vendor case tracks one of ours, so Home leaves it out (#419)
    { id: 'v1', caseNumber: 'FLX1', shortDescription: 'Vendor', accountName: 'Contoso', assignedUser: 'Kim Example', priority: '1 - Critical', isActive: true, openedAt: '2026-11-01', isVendorCase: true } as never,
  ]),
  mappings: [],
  tasks: [],
  resetDemoData: () => undefined,
};
let role = 'Admin';
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ isAuthenticatedMode: true, currentUserName: 'Kim Example', role, can: () => role === 'Admin' || role === 'Lead' }),
}));
// Data quality (#192) reads a report; follow-ups (#204) read a list
vi.mock('../api/client', () => ({
  apiJson: (path: string) => Promise.resolve(path === '/data-quality' ? { total: 3, checks: [] } : []),
}));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
const sig = (label: string, fired = true) => ({ key: label, label, fired, value: '' });
const health = {
  a1: { accountId: 'a1', score: 40, rag: 'Red', checkedAt: null, signals: [sig('Currently HOT'), sig('Open P1/P2 cases', false)] },
  a2: { accountId: 'a2', score: 70, rag: 'Amber', checkedAt: null, signals: [sig('Renewal due, no notice served')] },
  a3: { accountId: 'a3', score: 100, rag: 'Green', checkedAt: null, signals: [sig('Main contact inactive')] },
  a4: { accountId: 'a4', score: 10, rag: 'Red', checkedAt: null, signals: [sig('Currently HOT')] },
};
vi.mock('../components/accountHealth', async (original) => ({
  ...(await original<typeof import('../components/accountHealth')>()),
  useAccountHealth: () => health,
}));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

const { HomePage, HOME_CASE_LIMIT } = await import('./HomePage');

describe('HomePage', () => {
  let container: HTMLDivElement;
  let root: Root;

  function show(as: string) {
    role = as;
    act(() =>
      root.render(
        <MemoryRouter>
          <HomePage />
        </MemoryRouter>
      )
    );
    return [...container.querySelectorAll('.card-header h2')].map((h) => h.textContent);
  }

  beforeEach(() => {
    window.localStorage.clear();
    container = document.createElement('div');
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
  });

  it('greets the person and lists the first few open cases with a link to all of them', () => {
    show('Admin');
    expect(container.querySelector('h1')!.textContent).toContain(', Kim');
    expect(container.querySelectorAll('a[href^="/cases/"]')).toHaveLength(HOME_CASE_LIMIT);
    expect(container.textContent).toContain('Open all 8 cases');
  });

  it('lists the most urgent open case first, then the longest open', () => {
    show('Admin');
    const ids = [...container.querySelectorAll('a[href^="/cases/"]')].map((a) => a.getAttribute('href'));
    expect(ids.slice(0, 3)).toEqual(['/cases/c7', '/cases/c0', '/cases/c1']);
    expect(ids).not.toContain('/cases/v1');
  });

  it('puts My work first, with the person\'s HOT customer in Now and an empty line for empty groups', () => {
    show('Admin');
    const work = container.querySelector('.my-work')!;
    expect(container.querySelector('.card')).toBe(work);
    expect([...work.querySelectorAll('h3')].map((h) => h.textContent)).toEqual(['Now (2)', 'Today', 'Soon']);
    expect(work.querySelector('a.triage-item')!.getAttribute('href')).toBe('/accounts/a1?tab=hot');
    expect(work.textContent).toContain('Nothing coming up soon.');
    expect(work.querySelectorAll('.my-work-group.is-empty')).toHaveLength(2);
    expect(work.querySelector('details')).toBeNull();
    expect(container.textContent).not.toContain('Latest product releases');
  });

  it('shrinks My work to one line when nothing is due now, today or soon', () => {
    const owner = data.accounts[0].samSupportOwner;
    data.accounts[0].samSupportOwner = 'Someone Else';
    try {
      show('Admin');
      const work = container.querySelector('.my-work')!;
      expect(work.querySelector('.my-work-clear')!.textContent).toContain('all clear');
      expect(work.querySelectorAll('h3')).toHaveLength(0);
    } finally {
      data.accounts[0].samSupportOwner = owner;
    }
  });

  it('shows the data quality count to Admin only when the role may see it', async () => {
    await act(async () => void show('Admin'));
    expect(container.querySelector('a[href="/data-quality"]')!.textContent).toBe('Data quality: 3 issues');
    await act(async () => void show('Support'));
    expect(container.querySelector('a[href="/data-quality"]')).toBeNull();
  });

  it('lists Red then Amber accounts at risk with the signals that fired, leaving out Green and retired ones', () => {
    show('Admin'); // Team view: a Consultant's Home defaults to Mine (#175), which hides Fabrikam
    const risk = [...container.querySelectorAll('.card')].find((c) => c.querySelector('h2')?.textContent === 'At risk')!;
    const rows = [...risk.querySelectorAll('.triage-item')].map((r) => r.textContent);
    expect(rows).toHaveLength(2);
    expect(rows[0]).toContain('Contoso');
    expect(rows[0]).toContain('Currently HOT');
    expect(rows[0]).not.toContain('Open P1/P2');
    expect(rows[1]).toContain('Fabrikam');
    expect(risk.textContent).not.toContain('Quiet Co');
    expect(risk.textContent).not.toContain('Gone Co');
  });

  it("shows ORBIT's saved change since last week beside an at-risk account's score, and nothing when ORBIT has none", () => {
    const [a1, a2] = [health.a1, health.a2];
    health.a1 = { ...a1, trend: -6 } as typeof a1;
    health.a2 = { ...a2, trend: 0 } as typeof a2;
    try {
      show('Admin');
      const trends = () => {
        const risk = [...container.querySelectorAll('.card')].find((c) => c.querySelector('h2')?.textContent === 'At risk')!;
        return [...risk.querySelectorAll('.triage-item')].map((r) => r.querySelector('.risk-trend')?.textContent ?? null);
      };
      expect(trends()[0]).toContain('-6 since last week');
      expect(trends()[1]).toContain('No change since last week');
      [health.a1, health.a2] = [a1, a2];
      show('Admin');
      expect(trends()).toEqual([null, null]);
    } finally {
      [health.a1, health.a2] = [a1, a2];
    }
  });

  it('shows no score badge on an unscored account at risk', () => {
    const was = health.a2;
    health.a2 = { ...was, score: null, rag: null } as unknown as typeof was;
    show('Admin');
    health.a2 = was;
    const row = container.querySelector('a.triage-item[href="/accounts/a2"]')!;
    expect(row.textContent).not.toContain('Not scored');
    expect(row.querySelector('.status-dot')).toBeNull();
  });

  it('keeps the charts folded until asked, and remembers it', () => {
    const toggle = (name: string) => [...container.querySelectorAll('button')].find((b) => b.textContent === name)!;
    show('Admin');
    expect(container.querySelector('.visual-grid-section')).toBeNull();
    act(() => toggle('Show charts').click());
    expect(container.querySelector('.visual-grid-section')).not.toBeNull();
    act(() => root.unmount());
    root = createRoot(container);
    show('Admin');
    expect(toggle('Hide charts')).toBeDefined();
  });

  it('shows each role its own view', () => {
    const everything = ['My work', 'At risk', 'Open support cases', 'Open projects'];
    expect(show('Admin')).toEqual(everything);
    expect(show('Lead')).toEqual(everything);
    expect(show('Support')).toEqual(['My work', 'At risk', 'Open support cases']);
    expect(show('Consultant')).toEqual(everything);
    expect(show('CJT')).toEqual(['My work', 'At risk', 'Open projects']);
    expect(container.textContent).toContain('Upgrade project');
    expect(container.textContent).not.toContain('Finished project');
    expect(container.textContent).not.toContain('Open support cases');
  });

  it('leaves customers who have left, and their renewals, out of the counts', () => {
    show('Admin');
    act(() => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Team')!.click());
    expect(container.textContent).toContain('Of 3 managed customers');
    expect(container.textContent).toMatch(/Renewals to watch\s*2\D/);
  });

  it('switches between my work and the team, and remembers the choice', () => {
    const button = (name: string) => [...container.querySelectorAll('button')].find((b) => b.textContent === name)!;
    show('Support');
    expect(button('Mine').getAttribute('aria-pressed')).toBe('true');
    expect(container.textContent).toContain('Open all 7 cases');

    act(() => button('Team').click());
    expect(container.textContent).toContain('Open all 8 cases');

    act(() => root.unmount());
    root = createRoot(container);
    show('Support');
    expect(button('Team').getAttribute('aria-pressed')).toBe('true');
  });
});
