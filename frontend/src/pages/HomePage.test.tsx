import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data = {
  accounts: [{ id: 'a1', name: 'Contoso', isHotCustomer: true, samSupportOwner: 'Sam' }],
  renewals: [
    { id: 'r1', accountId: 'a1', accountName: 'Old Co', endDate: '2020-01-01', expired: true, noticeServed: false, licenseCount: 10 },
    { id: 'r2', accountId: 'a1', accountName: 'Soon Co', endDate: '2099-01-01', expired: false, noticeServed: true, licenseCount: 20 },
  ],
  projects: [],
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
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ isAuthenticatedMode: true, currentUserName: 'Owen Example' }) }));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

const { HomePage, HOME_CASE_LIMIT } = await import('./HomePage');

describe('HomePage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter>
          <HomePage />
        </MemoryRouter>
      )
    );
  });

  afterEach(() => {
    act(() => root.unmount());
  });

  it('greets the person and lists the first few open cases with a link to all of them', () => {
    expect(container.querySelector('h1')!.textContent).toContain(', Owen');
    expect(container.querySelectorAll('a[href^="/cases/"]')).toHaveLength(HOME_CASE_LIMIT);
    expect(container.textContent).toContain('Open all 8 cases');
  });

  it('shows renewals still to come, not expired ones, and no release notes card', () => {
    expect(container.textContent).toContain('Soon Co');
    expect(container.textContent).not.toContain('Old Co');
    expect(container.textContent).not.toContain('Latest product releases');
  });
});
