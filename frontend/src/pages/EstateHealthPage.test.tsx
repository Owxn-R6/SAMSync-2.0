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
};

vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Support', can: () => false, user: { id: 'usr-3', fullName: 'Samira Patel' } }),
}));
vi.mock('../context/ToastContext', () => ({
  useToast: () => ({ showToast: vi.fn() }),
}));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    accounts: [],
    servers: estateFixture.servers,
    addServer: vi.fn(),
    updateServer: vi.fn(),
    loadServers: vi.fn(async () => {}),
  }),
}));
vi.mock('../api/client', async (orig) => ({
  ...(await orig<typeof import('../api/client')>()),
  fetchWithFallback: vi.fn(async (endpoint: string) => ({
    fromApi: true,
    data: endpoint.includes('agent-config')
      ? { schemaVersion: 1, monitor: { serverId: 'srv-spe2', serverName: 'SC-SPE2-SLM01' } }
      : estateFixture,
  })),
}));

const { EstateHealthPage } = await import('./EstateHealthPage');

afterEach(() => {
  document.body.innerHTML = '';
  vi.restoreAllMocks();
});

describe('EstateHealthPage', () => {
  it('renders SPE cards, hosted servers, Snow Atlas tenants, filters issues only, and opens ServerDrawer from ?server=', async () => {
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
    expect(container.textContent).toContain('Atlas Cloud Co');
    expect(container.textContent).toContain('68 · Amber');
    expect(container.textContent).toContain('EXT-01');
    // Query param ?server=srv-spe2 opens the drawer with Active Alerts
    expect(container.textContent).toContain('Active Alerts & Live Telemetry');
    expect(container.textContent).toContain('Service SnowLicenseManagerWeb: Stopped');

    // Toggle "Issues only" hides the healthy server
    const issuesCheckbox = [...container.querySelectorAll('label')]
      .find((l) => l.textContent?.includes('Issues only'))!
      .querySelector('input')!;
    await act(async () => {
      issuesCheckbox.click();
    });
    expect(container.textContent).toContain('SC-SPE2-SLM01');
    expect(container.textContent).not.toContain('SC-DED-OK01');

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
});
