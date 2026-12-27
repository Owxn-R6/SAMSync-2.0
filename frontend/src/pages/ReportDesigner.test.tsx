import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { RoleContext, type RoleContextValue } from '../auth/RoleContext';
import { SamSyncDataContext, type SamSyncDataContextValue } from '../context/SamSyncDataContext';
import { ToastContext } from '../context/ToastContext';
import { ReportDesigner } from './ReportDesigner';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/client', () => ({
  apiJson: vi.fn(),
  fetchWithFallback: vi.fn(),
}));

import { apiJson, fetchWithFallback } from '../api/client';

function makeRoleValue(): RoleContextValue {
  return {
    role: 'Admin',
    setRole: () => undefined,
    currentUserName: 'Admin User',
    can: () => true,
    roleMatrix: { Admin: [], Lead: [], Consultant: [], Support: [], CJT: [], ReadOnly: [] },
    authStatus: 'authenticated',
    sessionExpired: false,
    user: { id: 'u1', email: 'admin@softcat.com', fullName: 'Admin User', role: 'Admin', mustChangePassword: false, mode: 'authenticated' },
    isAuthenticatedMode: true,
    impersonation: null,
    isImpersonating: false,
    stopImpersonation: async () => undefined,
    login: async () => { throw new Error('unused'); },
    logout: async () => undefined,
    changePassword: async () => undefined,
  };
}

function makeDataValue(): SamSyncDataContextValue {
  return {
    accounts: [
      { id: 'a1', name: 'Alpha', platform: 'Snow Atlas', isManagedService: true, isHotCustomer: true, deviceCount: 120 },
      { id: 'a2', name: 'Beta', platform: 'SLM', isManagedService: false, isHotCustomer: false, deviceCount: 80 },
    ] as SamSyncDataContextValue['accounts'],
    cases: [
      { id: 'c1', accountId: 'a1', priority: '1 - Critical', state: 'Open' },
    ] as unknown as SamSyncDataContextValue['cases'],
    renewals: [],
    projects: [],
    tasks: [],
    servers: [],
    contacts: [],
    accountProducts: [],
    accountConfigs: [],
    documents: [],
    mappings: [],
    users: [],
    loading: false,
    dataSource: 'api',
    refresh: async () => undefined,
  } as unknown as SamSyncDataContextValue;
}

const flush = () => act(async () => { await Promise.resolve(); await Promise.resolve(); });

describe('ReportDesigner', () => {
  afterEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = '';
  });

  it('renders starter template, adds page and visual, and saves report via POST /custom-reports', async () => {
    vi.mocked(apiJson).mockImplementation(async (endpoint: string, _role, opts) => {
      if (endpoint === '/custom-reports' && (!opts || opts.method === 'GET' || !opts.method)) {
        return [] as never;
      }
      if (endpoint === '/custom-reports' && opts?.method === 'POST') {
        const body = opts.body as { name: string; description: string; visibility: string; pagesJson: string };
        return {
          id: 'rpt-123',
          name: body.name,
          description: body.description,
          visibility: body.visibility,
          pagesJson: body.pagesJson,
          canEdit: true,
        } as never;
      }
      return [] as never;
    });

    vi.mocked(fetchWithFallback).mockResolvedValue({
      data: { generatedAt: '2026-12-27T00:00:00Z', servers: [], speEnvironments: [], snowAtlasTenants: [], snowSlmTenants: [] },
      fromApi: true,
    } as never);

    const toast = vi.fn();
    const host = document.createElement('div');
    document.body.appendChild(host);
    const root = createRoot(host);

    await act(async () => {
      root.render(
        <MemoryRouter>
          <RoleContext.Provider value={makeRoleValue()}>
            <SamSyncDataContext.Provider value={makeDataValue()}>
              <ToastContext.Provider value={{ showToast: toast }}>
                <ReportDesigner />
              </ToastContext.Provider>
            </SamSyncDataContext.Provider>
          </RoleContext.Provider>
        </MemoryRouter>
      );
    });
    await flush();

    // Starter template widgets rendered with live account count
    expect(host.textContent).toContain('Active Customers');
    expect(host.textContent).toContain('Customers by Platform');
    expect(host.textContent).toContain('2 records');

    // Add a second page
    const addPageBtn = [...host.querySelectorAll('button')].find((b) => b.textContent?.includes('Add Page'));
    expect(addPageBtn).toBeTruthy();
    await act(async () => {
      addPageBtn!.click();
    });
    expect(host.textContent).toContain('Page 3 is empty');

    // Add a visual to the new page
    const addVisualBtn = [...host.querySelectorAll('button')].find((b) => b.textContent?.includes('Add Visual'));
    expect(addVisualBtn).toBeTruthy();
    await act(async () => {
      addVisualBtn!.click();
    });
    expect(host.textContent).toContain('New Bar Chart');

    // Save the report
    const saveBtn = [...host.querySelectorAll('button')].find((b) => b.textContent?.trim().startsWith('Save'));
    expect(saveBtn).toBeTruthy();
    await act(async () => {
      saveBtn!.click();
    });
    await flush();

    const postCall = vi.mocked(apiJson).mock.calls.find(
      (c) => c[0] === '/custom-reports' && c[2]?.method === 'POST'
    );
    expect(postCall).toBeTruthy();
    const sentBody = postCall![2]!.body as { pagesJson: string };
    const parsedPages = JSON.parse(sentBody.pagesJson) as Array<{ title: string; widgets: unknown[] }>;
    expect(parsedPages).toHaveLength(3);
    expect(parsedPages[2].widgets).toHaveLength(1);

    await act(async () => {
      root.unmount();
    });
  });
});
