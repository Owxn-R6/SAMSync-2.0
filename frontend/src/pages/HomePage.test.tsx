import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data = {
  accounts: [
    { id: 'a1', name: 'Contoso', isHotCustomer: true, samSupportOwner: 'Sam' },
    { id: 'a2', name: 'Fabrikam', isHotCustomer: false },
    { id: 'a3', name: 'Quiet Co', isHotCustomer: false },
    { id: 'a4', name: 'Gone Co', isHotCustomer: false, isRetired: true },
  ],
  renewals: [
    { id: 'r1', accountId: 'a1', accountName: 'Old Co', endDate: '2020-01-01', expired: true, noticeServed: false, licenseCount: 10 },
    { id: 'r2', accountId: 'a1', accountName: 'Soon Co', endDate: '2099-01-01', expired: false, noticeServed: true, licenseCount: 20 },
  ],
  projects: [
    { id: 'p1', projectName: 'Upgrade project', accountName: 'Contoso', workType: 'Upgrade', consultant: 'Sam', status: 'In Progress' },
    { id: 'p2', projectName: 'Finished project', accountName: 'Contoso', workType: 'Scoping', consultant: 'Sam', status: 'Completed' },
  ],
  cases: Array.from({ length: 8 }, (_, i) => ({
    id: `c${i}`,
    caseNumber: `CS00${i}`,
    shortDescription: `Case ${i}`,
    accountName: 'Contoso',
    assignedUser: 'Sam',
    priority: 'P2',
    isActive: true,
  })),
  mappings: [],
  resetDemoData: () => undefined,
};
let role = 'Admin';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ isAuthenticatedMode: true, currentUserName: 'Owen Example', role }) }));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
const sig = (label: string, fired = true) => ({ key: label, label, fired, value: '', points: fired ? 10 : 0 });
const health = {
  a1: { accountId: 'a1', score: 50, rag: 'Red', signals: [sig('Currently HOT'), sig('Open P1/P2 cases', false)] },
  a2: { accountId: 'a2', score: 75, rag: 'Amber', signals: [sig('Renewal due, no notice served')] },
  a3: { accountId: 'a3', score: 100, rag: 'Green', signals: [] },
  a4: { accountId: 'a4', score: 10, rag: 'Red', signals: [sig('Currently HOT')] },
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
    container = document.createElement('div');
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
  });

  it('greets the person and lists the first few open cases with a link to all of them', () => {
    show('Admin');
    expect(container.querySelector('h1')!.textContent).toContain(', Owen');
    expect(container.querySelectorAll('a[href^="/cases/"]')).toHaveLength(HOME_CASE_LIMIT);
    expect(container.textContent).toContain('Open all 8 cases');
  });

  it('shows renewals still to come, not expired ones, and no release notes card', () => {
    show('Admin');
    expect(container.textContent).toContain('Soon Co');
    expect(container.textContent).not.toContain('Old Co');
    expect(container.textContent).not.toContain('Latest product releases');
  });

  it('lists Red then Amber accounts at risk with the signals that fired, leaving out Green and retired ones', () => {
    show('Consultant');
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

  it('shows each role its own view', () => {
    const everything = ['At risk', 'Open support cases', 'Open projects', 'HOT escalations', 'Upcoming renewals'];
    expect(show('Admin')).toEqual(everything);
    expect(show('Lead')).toEqual(everything);
    expect(show('Support')).toEqual(['At risk', 'Open support cases', 'HOT escalations']);
    expect(show('Consultant')).toEqual(['At risk', 'Open support cases', 'Open projects']);
    expect(show('CJT')).toEqual(['At risk', 'Open projects', 'Upcoming renewals']);
    expect(container.textContent).toContain('Upgrade project');
    expect(container.textContent).not.toContain('Finished project');
    expect(container.textContent).not.toContain('Open support cases');
  });
});
