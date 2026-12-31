import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { EstateHealthResponse } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const estateFixture: EstateHealthResponse = {
  generatedAt: '2026-12-26T12:00:00Z',
  servers: [
    {
      id: 'srv-spe2',
      serverName: 'SC-SPE2-SLM01',
      accountId: '',
      accountName: '',
      owner: 'Softcat Owned',
      purpose: 'SLM',
      hostingType: 'SPE',
      speEnvironment: '2',
      impactedAccounts: [{ id: 'acc-1', name: 'Alpha SPE Co', isHotCustomer: true }],
      activeIssues: ['Service SnowLicenseManagerWeb: Stopped'],
      applicationVersion: '9.35.0',
      operatingSystem: 'Windows Server 2022',
      cpuSpec: '16 vCPU',
      ramGb: 64,
      diskStorageSummary: '',
      backupMethod: 'Druva',
      backupFrequency: 'Daily',
      backupRetentionPeriod: '30 Days',
      hardwareSpecStatus: 'Green',
      hardwareSpecComment: '',
      applicationVersionStatus: 'Green',
      applicationVersionComment: '',
      cpuUsagePercent: 45,
      ramUsageGb: 30,
      drives: [],
      services: [{ serviceName: 'SnowLicenseManagerWeb', status: 'Stopped' }],
      automations: [],
      monitorRag: 'Red',
      lastTelemetryAt: new Date().toISOString(),
    },
    {
      id: 'srv-ded-ok',
      serverName: 'SC-DED-OK01',
      accountId: 'acc-2',
      accountName: 'Healthy Dedicated Co',
      owner: 'Softcat Owned',
      purpose: 'Snow Inventory Server',
      hostingType: 'Dedicated',
      impactedAccounts: [{ id: 'acc-2', name: 'Healthy Dedicated Co' }],
      activeIssues: [],
      applicationVersion: '6.9.2',
      operatingSystem: 'Windows Server 2022',
      cpuSpec: '8 vCPU',
      ramGb: 32,
      diskStorageSummary: '',
      backupMethod: 'Druva',
      backupFrequency: 'Daily',
      backupRetentionPeriod: '30 Days',
      hardwareSpecStatus: 'Green',
      hardwareSpecComment: '',
      applicationVersionStatus: 'Green',
      applicationVersionComment: '',
      cpuUsagePercent: 20,
      ramUsageGb: 10,
      drives: [],
      services: [{ serviceName: 'SnowInventoryServer5', status: 'Running' }],
      automations: [],
      monitorRag: 'Green',
      lastTelemetryAt: new Date().toISOString(),
    },
  ],
  speEnvironments: [
    {
      speEnvironment: '2',
      worstRag: 'Red',
      serverCount: 1,
      customerCount: 1,
      activeIssueCount: 1,
      servers: ['SC-SPE2-SLM01'],
      impactedAccounts: [{ id: 'acc-1', name: 'Alpha SPE Co', isHotCustomer: true }],
    },
  ],
  snowAtlasTenants: [
    {
      accountId: 'acc-atlas-1',
      accountName: 'Atlas Cloud Co',
      platformLocation: 'UK South',
      isHotCustomer: false,
      samSupportOwner: 'Samira Patel',
      samSupportOwnerUserId: 'usr-3',
      orbitScore: 68,
      orbitRag: 'Amber',
      status: 'ok',
      checkedAt: new Date().toISOString(),
      activeDevices: 1200,
      reportingDevices: 1100,
      reportingPct: 91.6,
      unseen90Days: 22,
      extenders: [{ name: 'EXT-01', status: 'Stopped', release: null, lastHeartbeat: null, disabled: false, state: 'red' }],
      connectorCount: 2,
      failingConnectorCount: 1,
      connectorAlerts: ['M365: Token expired'],
      readProblems: [],
      needsAttention: true,
      attentionReasons: ['1 extender red', '1 connector alert', 'ORBIT health: Amber'],
    },
  ],
  snowSlmTenants: [
    {
      accountId: 'acc-slm-1',
      accountName: 'SLM Dedicated Co',
      platform: 'SLM',
      platformLocation: 'Dedicated',
      isHotCustomer: false,
      samSupportOwner: 'Samira Patel',
      samSupportOwnerUserId: 'usr-3',
      orbitScore: 86,
      orbitRag: 'Green',
      status: 'ok',
      isSpeShared: false,
      checkedAt: new Date().toISOString(),
      activeDevices: 500,
      reportingDevices: 475,
      reportingPct: 95,
      unseen90Days: 8,
      usersCount: 410,
      applicationsCount: 180,
      licencesCount: 75,
      agentVersionsCount: 2,
      agentsChecked: 490,
      agentsSampled: false,
      readProblems: [],
      needsAttention: false,
      attentionReasons: [],
    },
  ],
};

const auth = vi.hoisted(() => ({ role: 'Support', can: (): boolean => false }));
const updateServer = vi.hoisted(() => vi.fn(async (s: unknown) => s));
const deleteServer = vi.hoisted(() => vi.fn(async () => {}));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ ...auth, user: { id: 'usr-3', fullName: 'Samira Patel' } }),
}));
vi.mock('../context/ToastContext', () => ({
  useToast: () => ({ showToast: vi.fn() }),
}));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    accounts: [],
    servers: estateFixture.servers,
    addServer: vi.fn(),
    updateServer,
    deleteServer,
    loadServers: vi.fn(async () => {}),
  }),
}));
vi.mock('../api/client', async (orig) => ({
  ...(await orig<typeof import('../api/client')>()),
  fetchWithFallback: vi.fn(async (endpoint: string) => ({
    fromApi: true,
    data: endpoint.includes('agent-config')
      ? { schemaVersion: 1, monitor: { serverId: 'srv-spe2', serverName: 'SC-SPE2-SLM01' } }
      : endpoint.endsWith('/history')
        ? [
            { date: '2026-12-01', cpuPeakPercent: 41, ramPeakGb: 8 },
            { date: '2026-12-02', cpuPeakPercent: 88, ramPeakGb: 12 },
          ]
      : estateFixture,
  })),
}));

const { EstateHealthPage } = await import('./EstateHealthPage');

afterEach(() => {
  document.body.innerHTML = '';
  vi.restoreAllMocks();
});

describe('EstateHealthPage', () => {
  it('renders SPE cards, hosted servers, Snow SLM and Snow Atlas tenants, filters issues only, and opens ServerDrawer from ?server=', async () => {
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);

    await act(async () => {
      root.render(
        <MemoryRouter initialEntries={['/estate-health?server=srv-spe2']}>
          <Routes>
            <Route path="/estate-health" element={<EstateHealthPage />} />
          </Routes>
        </MemoryRouter>
      );
    });

    expect(container.textContent).toContain('Estate Health');
    expect(container.textContent).toContain('SPE 2');
    expect(container.textContent).toContain('SC-SPE2-SLM01');
    expect(container.textContent).toContain('SC-DED-OK01');
    expect(container.textContent).toContain('SLM Dedicated Co');
    expect(container.textContent).toContain('86 · Green');
    expect(container.textContent).toContain('Atlas Cloud Co');
    expect(container.textContent).toContain('68 · Amber');
    expect(container.textContent).toContain('EXT-01');
    // Query param ?server=srv-spe2 opens the drawer with Active Alerts
    const alertsRegion = container.querySelector('[aria-labelledby="srv-alerts"]')!;
    expect(alertsRegion.textContent).toContain('Windows service is Stopped');
    expect(alertsRegion.textContent).toContain('SnowLicenseManagerWeb');
    expect(container.querySelector('[aria-labelledby="srv-history"]')!.textContent).toContain('Highest 88% on 2 Dec 2026');

    // Toggle "Issues only" hides the healthy server and healthy SLM tenant
    const issuesCheckbox = [...container.querySelectorAll('label')]
      .find((l) => l.textContent?.includes('Issues only'))!
      .querySelector('input')!;
    await act(async () => {
      issuesCheckbox.click();
    });
    const filteredTables = [...container.querySelectorAll('table')].map((t) => t.textContent ?? '').join(' ');
    expect(filteredTables).toContain('SC-SPE2-SLM01');
    expect(filteredTables).not.toContain('SC-DED-OK01');
    expect(filteredTables).not.toContain('SLM Dedicated Co');

    // Turn "Issues only" back off and switch to the Snow SLM tab
    await act(async () => {
      issuesCheckbox.click();
    });
    const slmTabBtn = [...container.querySelectorAll('button.tab-btn')].find((b) =>
      b.textContent?.includes('Snow SLM')
    ) as HTMLButtonElement;
    await act(async () => {
      slmTabBtn.click();
    });
    expect(container.textContent).toContain('SLM Dedicated Co');
    expect(container.textContent).not.toContain('Atlas Cloud Co');

    // Config button calls downloadAgentConfig without crashing
    const createObjectURL = vi.fn(() => 'blob:mock');
    const revokeObjectURL = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', { value: createObjectURL, configurable: true });
    Object.defineProperty(URL, 'revokeObjectURL', { value: revokeObjectURL, configurable: true });
    const configBtn = [...container.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Download Agent Config')
    )!;
    await act(async () => {
      configBtn.click();
    });
    expect(createObjectURL).toHaveBeenCalledTimes(1);
    expect(revokeObjectURL).toHaveBeenCalledTimes(1);
  });

  it('opens from each summary number exactly what it counted', async () => {
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter>
          <EstateHealthPage />
        </MemoryRouter>
      )
    );
    // A number's name is its aria-label; a badge's is its own words followed by what it opens
    const press = (name: string) =>
      act(async () => [...container.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent!).endsWith(name))!.click());
    const rows = (view: string) => [...container.querySelectorAll(`#estate-${view} tbody tr`)].map((r) => r.textContent!);
    const server = (view: string) => rows(view).map((t) => t.match(/SC-(SPE2-SLM01|DED-OK01)/)![0]);

    await press('2 hosted servers — show them');
    expect(server('servers')).toHaveLength(2);
    await press('1 healthy servers — show it');
    expect(server('servers')).toEqual(['SC-DED-OK01']);
    await press('1 alerting servers — show it');
    expect(server('servers')).toEqual(['SC-SPE2-SLM01']);
    await press('1 shared SPE environments — show it');
    expect(container.querySelectorAll('[data-testid^="spe-card-"]')).toHaveLength(1);
    await press('1 Snow SLM customers — show it');
    expect(rows('slm')).toHaveLength(1);
    await press('1 healthy Snow SLM customers — show it');
    expect(rows('slm')[0]).toContain('SLM Dedicated Co');
    await press('1 Snow Atlas tenants — show it');
    expect(rows('atlas')).toHaveLength(1);
    await press('1 Snow Atlas tenants needing attention — show it');
    expect(rows('atlas')[0]).toContain('Atlas Cloud Co');
    await press('1 customers affected by alerts — show it');
    expect([...container.querySelectorAll('[role="dialog"] li')].map((li) => li.textContent)).toEqual(['Alpha SPE Co']);
    act(() => root.unmount());
  });

  const openServer = async (id: string) => {
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter initialEntries={[`/estate-health?server=${id}`]}>
          <EstateHealthPage />
        </MemoryRouter>
      )
    );
    const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);
    return { container, root, button };
  };

  it('lets someone who can edit servers set a customer on a server that has none, and hides Delete from non-Admins', async () => {
    auth.can = () => true;
    estateFixture.servers.push({ ...estateFixture.servers[0], id: 'srv-none', serverName: 'SC-NEW01', hostingType: 'Dedicated', speEnvironment: null, accountId: '', accountName: '', linkedAccountIds: [], impactedAccounts: [], lastTelemetryAt: null, monitorRag: null });
    const { container, root, button } = await openServer('srv-none');

    expect(container.textContent).toContain('No customer set');
    expect(container.textContent).toContain('Never reported: Sync has not had a check-in');
    expect(container.querySelector<HTMLInputElement>('#doc-account-link')!.disabled).toBe(false);
    expect(button('Delete server')).toBeUndefined();
    await act(async () => button('Save Server')!.click());
    expect(updateServer).toHaveBeenCalledWith(expect.objectContaining({ id: 'srv-none' }));
    estateFixture.servers.pop();
    act(() => root.unmount());
  });

  it('keeps agent config outside the scrolling body, lists problems first and folds healthy rows away', async () => {
    const base = estateFixture.servers[0];
    estateFixture.servers.push({
      ...base,
      id: 'srv-mixed',
      serverName: 'SC-MIX01',
      activeIssues: [],
      services: [
        { serviceName: 'AlphaService', status: 'Running' },
        { serviceName: 'BetaService', status: 'StartPending' },
        { serviceName: 'GammaService', status: 'Stopped' },
        { serviceName: 'DeltaService', status: 'Running' },
      ],
      drives: [{ driveName: 'D:', totalGb: 100, freeGb: 12 }],
    });
    const { container, root } = await openServer('srv-mixed');
    const region = (id: string) => container.querySelector(`[aria-labelledby="${id}"]`)!;

    const download = [...container.querySelectorAll('.drawer button')].find((b) => b.textContent?.includes('Download Agent Config'))!;
    expect(download.closest('.drawer-body, form')).toBeNull();
    expect(container.querySelector('[aria-label="Agent config"]')!.textContent).toContain('Copy');

    const alerts = [...region('srv-alerts').querySelectorAll('li')].map((li) => li.textContent!);
    expect(alerts[0]).toContain('CriticalWindows service is Stopped');
    expect(alerts.slice(1).every((t) => t.startsWith('Warning'))).toBe(true);
    expect(region('srv-summary').textContent).toContain('1 critical, 2 warning');

    const services = region('srv-services');
    const rows = [...services.querySelectorAll('li')].map((li) => li.querySelector('.srv-name')!.textContent);
    expect(rows).toEqual(['GammaService', 'BetaService', 'AlphaService', 'DeltaService']);
    const fold = services.querySelector('details')!;
    expect(fold.open).toBe(false);
    expect(fold.querySelector('summary')!.textContent).toBe('2 services running');
    expect(fold.textContent).not.toContain('GammaService');

    estateFixture.servers.pop();
    act(() => root.unmount());
  });

  it('lets an Admin delete a server only after typing its name', async () => {
    auth.role = 'Admin';
    const { container, root, button } = await openServer('srv-spe2');

    await act(async () => button('Delete server')!.click());
    const dialog = () => container.querySelector('[aria-labelledby="delete-account-title"]')!;
    expect(dialog().textContent).toContain('will register it again');
    const confirm = () => dialog().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(confirm().disabled).toBe(true);
    const input = dialog().querySelector('input')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, 'SC-SPE2-SLM01');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => confirm().click());
    expect(deleteServer).toHaveBeenCalledWith('srv-spe2');
    act(() => root.unmount());
  });
});
