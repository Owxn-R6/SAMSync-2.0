import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data = {
  accounts: [{ id: 'a1', name: 'Contoso', isHotCustomer: true, samSupportOwner: 'Owen Example' }],
  renewals: [
    { id: 'r1', accountId: 'a1', accountName: 'Old Co', endDate: '2020-01-01', expired: true, noticeServed: false, licenseCount: 10 },
    { id: 'r2', accountId: 'a1', accountName: 'Soon Co', endDate: '2099-01-01', expired: false, noticeServed: true, licenseCount: 20 },
  ],
  projects: [
    { id: 'p1', projectName: 'Upgrade project', accountName: 'Contoso', workType: 'Upgrade', consultant: 'Owen Example', status: 'In Progress' },
    { id: 'p2', projectName: 'Finished project', accountName: 'Contoso', workType: 'Scoping', consultant: 'Owen Example', status: 'Completed' },
  ],
  cases: Array.from({ length: 8 }, (_, i) => ({
    id: `c${i}`,
    caseNumber: `CS00${i}`,
    shortDescription: `Case ${i}`,
    accountName: 'Contoso',
    assignedUser: i === 0 ? 'Someone Else' : 'Owen Example',
    priority: 'P2',
    isActive: true,
  })),
  mappings: [],
  resetDemoData: () => undefined,
};
let role = 'Admin';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ isAuthenticatedMode: true, currentUserName: 'Owen Example', role }) }));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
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

  it('shows each role its own view', () => {
    const everything = ['Open support cases', 'Open projects', 'HOT escalations', 'Upcoming renewals'];
    expect(show('Admin')).toEqual(everything);
    expect(show('Lead')).toEqual(everything);
    expect(show('Support')).toEqual(['Open support cases', 'HOT escalations']);
    expect(show('Consultant')).toEqual(['Open support cases', 'Open projects']);
    expect(show('CJT')).toEqual(['Open projects', 'Upcoming renewals']);
    expect(container.textContent).toContain('Upgrade project');
    expect(container.textContent).not.toContain('Finished project');
    expect(container.textContent).not.toContain('Open support cases');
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
