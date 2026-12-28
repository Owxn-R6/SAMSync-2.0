import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { MasterServer, SamDocument } from '../../types';

vi.mock('../../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Consultant', can: () => false }),
}));

const { ServersTab } = await import('./ServersTab');

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const draft = { accountId: 'acc-1', accountName: 'Alpha Ltd' } as SamDocument;

afterEach(() => {
  document.body.innerHTML = '';
});

describe('ServersTab monitor telemetry', () => {
  it('renders monitor RAG, stale/offline check-in, folder backlog, and database availability', async () => {
    const now = Date.now();
    const servers: MasterServer[] = [
      {
        id: 'srv-1',
        serverName: 'ALPHA-SLM-01',
        accountId: 'acc-1',
        accountName: 'Alpha Ltd',
        owner: 'Softcat Owned',
        purpose: 'SLM',
        hostingType: 'SPE',
        speEnvironment: '2',
        applicationVersion: '9.34.1',
        operatingSystem: 'Windows Server 2022',
        cpuSpec: '8 vCPU',
        ramGb: 32,
        diskStorageSummary: 'C: 120 GB',
        backupMethod: 'Druva',
        backupFrequency: 'Daily',
        backupRetentionPeriod: '30d',
        hardwareSpecStatus: 'Green',
        hardwareSpecComment: '',
        applicationVersionStatus: 'Green',
        applicationVersionComment: '',
        cpuUsagePercent: 28,
        ramUsageGb: 14,
        drives: [],
        services: [],
        automations: [],
        lastTelemetryAt: new Date(now - 20 * 60_000).toISOString(),
        monitorRag: 'Amber',
        folders: [{ path: 'C:\\Incoming', fileCount: 15, oldestFileAgeMinutes: 4, isErrorFolder: false, status: 'Green' }],
        database: { reachable: true, latencyMs: 14, status: 'Green', databases: [{ name: 'SLM', state: 'ONLINE' }] },
      },
      {
        id: 'srv-2',
        serverName: 'ALPHA-LEGACY-01',
        accountId: 'acc-1',
        accountName: 'Alpha Ltd',
        owner: 'Customer Owned',
        purpose: 'Snow Gateway',
        applicationVersion: '2.0',
        operatingSystem: 'Windows Server 2019',
        cpuSpec: '4 vCPU',
        ramGb: 16,
        diskStorageSummary: '',
        backupMethod: 'No Backups',
        backupFrequency: '',
        backupRetentionPeriod: '',
        hardwareSpecStatus: 'Green',
        hardwareSpecComment: '',
        applicationVersionStatus: 'Green',
        applicationVersionComment: '',
        cpuUsagePercent: 0,
        ramUsageGb: 0,
        drives: [],
        services: [],
        automations: [],
      },
    ];

    const container = document.createElement('div');
    document.body.appendChild(container);
    await act(async () => {
      createRoot(container).render(
        <ServersTab draft={draft} canEdit={false} linkedServers={servers} setEditingServer={() => {}} />
      );
    });

    expect(container.textContent).toContain('SPE 2');
    expect(container.textContent).toContain('Dedicated');
    expect(container.textContent).toContain('Amber');
    expect(container.textContent).toContain('Stale');
    expect(container.textContent).toContain('1 ok · 15 files');
    expect(container.textContent).toContain('Online (14 ms)');
    expect(container.textContent).toContain('Not monitored');
    expect(container.textContent).toContain('Config');
  });
});
