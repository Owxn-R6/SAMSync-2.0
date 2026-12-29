import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { ConnectionDataset, PlatformConnection } from '../types';
import { areaOf, groupByArea, loadView, saveView } from './connectionAreas';
import { ConnectionsPage } from './ConnectionsPage';

const confirm = vi.hoisted(() => vi.fn<(o: { title: string; message?: string }) => Promise<boolean>>());
vi.mock('../utils/confirmDialog', () => ({ confirmDialog: confirm }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() },
}));

const conn = (id: string, platformType: string, accountName: string | null) =>
  ({ id, platformType, displayName: `${platformType} ${id}`, accountName, baseUrl: 'https://x.test', isEnabled: true, hasCredentials: true, authMode: 'None', circuitState: 'Closed', consecutiveFailures: 0, lastTestStatus: 'Succeeded' }) as PlatformConnection;
const ds = (id: string, connectionId: string, isEnabled = true) =>
  ({ id, connectionId, datasetKey: `key-${id}`, displayName: id, direction: 'Inbound', targetSchema: 'shared', targetTable: 't', pollingIntervalMinutes: 60, isEnabled, selectedFields: [], filterConfigJson: '{}' }) as unknown as ConnectionDataset;

const AREA_ORDER = ['Flexera › Snow Atlas (1)', 'Riverbed Aternity DEX (1)', 'ServiceNow (1)'];
const connections = [conn('sn', 'ServiceNow', null), conn('atlas', 'SnowAtlas', 'Contoso'), conn('ater', 'Aternity', 'Northwind')];
const datasets = [ds('d1', 'atlas'), ds('d2', 'sn'), ds('d3', 'sn', false), ds('gone', 'archived')];

function mount(path: string, onToast: (msg: string, kind?: 'info' | 'error') => void = () => undefined, more: { connections: PlatformConnection[]; datasets: ConnectionDataset[]; servers?: object[] } = { connections: [], datasets: [] }) {
  vi.mocked(adminApi.get).mockImplementation(async (url: string) => {
    if (url === '/api/connections') return { connections: [...connections, ...more.connections], accounts: [] } as never;
    if (url === '/api/connections/catalog') return { datasets: [] } as never;
    if (url === '/api/server-monitor/status') return { servers: more.servers ?? [] } as never;
    if (url === '/api/connections/datasets') return { datasets: [...datasets, ...more.datasets] } as never;
    return { datasets: [] } as never;
  });
  const host = document.createElement('div');
  document.body.appendChild(host);
  const root = createRoot(host);
  act(() =>
    root.render(
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/connections/:vendor?/:platform?" element={<ConnectionsPage onToast={onToast} currentUserId="admin-1" />} />
        </Routes>
      </MemoryRouter>
    )
  );
  return { host, unmount: () => act(() => root.unmount()) };
}

const button = (host: HTMLElement, text: string) => [...host.querySelectorAll('button')].find((b) => b.textContent?.startsWith(text))!;
const flush = () => act(async () => undefined);

afterEach(() => {
  vi.unstubAllGlobals();
  vi.clearAllMocks();
  localStorage.clear();
  document.body.innerHTML = '';
});

describe('connection areas (issue #421)', () => {
  it('names the area the category view puts a connection under', () => {
    expect(areaOf({ platformType: 'SnowAtlas' }).name).toBe('Flexera › Snow Atlas');
    expect(areaOf({ platformType: 'ServiceNow' })).toEqual({ key: 'servicenow/servicenow', name: 'ServiceNow', link: '/connections/servicenow' });
  });

  it('groups in the category view order and drops unknown connections', () => {
    const byId = new Map(connections.map((c) => [c.id, c]));
    const groups = groupByArea(datasets, (d) => byId.get(d.connectionId));
    expect(groups.map(([a, list]) => [a.name, list.map((d) => d.id)])).toEqual([
      ['Flexera › Snow Atlas', ['d1']],
      ['ServiceNow', ['d2', 'd3']],
    ]);
  });

  it('remembers the view per admin', () => {
    expect(loadView('a')).toBe('category');
    saveView('a', 'list');
    expect(loadView('a')).toBe('list');
    expect(loadView('b')).toBe('category');
  });
});

describe('ConnectionsPage (issue #421)', () => {
  it('switches to the list view, grouped by area, and keeps it next time', async () => {
    const first = mount('/connections');
    await flush();
    expect(first.host.querySelector('.vendor-doors')).not.toBeNull();
    act(() => button(first.host, 'List').click());
    expect(first.host.querySelector('.vendor-doors')).toBeNull();
    const areas = [...first.host.querySelectorAll('tr.group-row')].map((r) => r.textContent);
    expect(areas).toEqual(AREA_ORDER);
    first.unmount();

    const again = mount('/connections');
    await flush();
    expect(again.host.querySelector('.vendor-doors')).toBeNull();
    expect(button(again.host, 'List').getAttribute('aria-pressed')).toBe('true');
  });

  it('shows all customers grouped by area, starts a background poll of the enabled ones and follows it', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    confirm.mockResolvedValue(true);
    const toast = vi.fn();
    const item = (datasetId: string, status: string, polledCount = 0, message: string | null = null) => ({ datasetId, datasetKey: null, status, polledCount, message });
    const run = (status: string, items: ReturnType<typeof item>[]) => ({
      id: 'r1', status, triggeredBy: 'admin@example.com', errorMessage: null, requested: 2,
      done: items.filter((i) => !['queued', 'running'].includes(i.status)).length,
      succeeded: items.filter((i) => i.status === 'succeeded').length, failed: 0, skipped: 0, results: items,
    });
    vi.mocked(adminApi.post).mockResolvedValue({ alreadyRunning: false, run: run('queued', [item('d1', 'queued'), item('d2', 'queued')]) } as never);
    const { host } = mount('/connections?tab=datasets', toast);
    const progress = [run('running', [item('d1', 'succeeded', 7), item('d2', 'running')]), run('finished', [item('d1', 'succeeded', 7), item('d2', 'succeeded', 3)])];
    const get = vi.mocked(adminApi.get).getMockImplementation()!;
    vi.mocked(adminApi.get).mockImplementation(async (url: string) =>
      url === '/api/connections/datasets/poll-all' ? ({ run: (vi.mocked(adminApi.post).mock.calls.length ? progress.shift() : null) ?? null } as never) : get(url)
    );
    await flush();
    expect(button(host, 'Poll all now')).toBeUndefined();

    const all = [...host.querySelectorAll('label')].find((l) => l.textContent === 'All customers')!.querySelector('input')!;
    act(() => all.click());
    await flush();
    expect(vi.mocked(adminApi.get)).toHaveBeenCalledWith('/api/connections/datasets');
    expect([...host.querySelectorAll('tr.group-row')].map((r) => r.textContent)).toEqual(['Flexera › Snow Atlas (1)', 'ServiceNow (2)']);
    expect(host.textContent).not.toContain('key-gone');

    await act(async () => button(host, 'Poll all now (2)').click());
    expect(confirm).toHaveBeenCalled();
    expect(adminApi.post).toHaveBeenCalledWith('/api/connections/datasets/poll-all', { datasetIds: ['d1', 'd2'] });
    expect(host.textContent).toContain('Polling all: 0 of 2 done');
    expect(button(host, 'Polling all')!.disabled).toBe(true);

    await act(async () => vi.advanceTimersByTime(3000));
    expect(host.textContent).toContain('Polling all: 1 of 2 done');
    expect(host.textContent).toContain('This carries on if you leave the page.');

    await act(async () => vi.advanceTimersByTime(3000));
    expect(host.textContent).toContain('Poll all finished');
    expect(host.textContent).toContain('Poll all: 2 of 2 succeeded, 0 failed, 0 skipped.');
    expect(toast).toHaveBeenCalledWith('Poll all: 2 of 2 succeeded, 0 failed, 0 skipped.', 'info');
    vi.useRealTimers();
  });

  it('picks up a run that is still going when the page is opened again', async () => {
    const { host } = mount('/connections?tab=datasets');
    const get = vi.mocked(adminApi.get).getMockImplementation()!;
    vi.mocked(adminApi.get).mockImplementation(async (url: string) =>
      url === '/api/connections/datasets/poll-all'
        ? ({ run: { id: 'r9', status: 'running', triggeredBy: 'admin@example.com', errorMessage: null, requested: 3, done: 1, succeeded: 1, failed: 0, skipped: 0, results: [] } } as never)
        : get(url)
    );
    await flush();
    act(() => [...host.querySelectorAll('label')].find((l) => l.textContent === 'All customers')!.querySelector('input')!.click());
    await flush();
    expect(host.textContent).toContain('Polling all: 1 of 3 done');
    expect(button(host, 'Polling all')!.disabled).toBe(true);
  });

  it('does nothing when the confirm is cancelled', async () => {
    confirm.mockResolvedValue(false);
    const { host } = mount('/connections?tab=datasets');
    await flush();
    act(() => [...host.querySelectorAll('label')].find((l) => l.textContent === 'All customers')!.querySelector('input')!.click());
    await flush();
    await act(async () => button(host, 'Poll all now').click());
    expect(adminApi.post).not.toHaveBeenCalled();
  });

  it('leaves data sets sent in by their own job out of Poll all (issue #467)', async () => {
    confirm.mockResolvedValue(false);
    const { host } = mount('/connections?tab=datasets', undefined, { connections: [conn('fc', 'FlexeraCommunity', null)], datasets: [ds('d4', 'fc')] });
    await flush();
    act(() => [...host.querySelectorAll('label')].find((l) => l.textContent === 'All customers')!.querySelector('input')!.click());
    await flush();
    expect(host.textContent).toContain('d4');
    expect(button(host, 'Poll all now (2)')).toBeDefined();
  });
});

describe('server monitor tab', () => {
  it('offers the installer and the setup steps', async () => {
    const { host } = mount('/connections?tab=server-monitor');
    await flush();
    const link = [...host.querySelectorAll('a')].find((a) => a.textContent === 'Download installer (.msi)')!;
    expect(link.getAttribute('href')).toBe('https://github.com/Owxn-R6/SAMSync-2.0/releases/download/service-monitor-latest/SyncServiceMonitor-win-x64.msi');
    expect(host.querySelectorAll('ol > li')).toHaveLength(2);
    expect(host.querySelector('a[href="/api-clients"]')).not.toBeNull();
    expect(host.querySelector('pre')!.textContent).toContain('msiexec /i SyncServiceMonitor-win-x64.msi');
    expect(host.textContent).toContain('No servers have reported yet');
    expect(host.querySelector('table')).toBeNull();
  });

  it('counts the servers reporting and lists each one', async () => {
    const at = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();
    const server = (serverName: string, status: string, lastHeartbeat: string | null) => ({ serverName, purpose: 'SLM', accountName: null, lastHeartbeat, status });
    const { host } = mount('/connections?tab=server-monitor', undefined, {
      connections: [],
      datasets: [],
      servers: [server('APP01', 'late', at(120)), server('APP02', 'ok', at(5)), server('APP03', 'never', null)],
    });
    await flush();
    expect(host.textContent).toContain('Servers reporting: 1 of 3 monitored · last heartbeat 5 minutes ago');
    expect([...host.querySelectorAll('tbody tr')].map((r) => r.lastElementChild!.textContent)).toEqual(['Late', 'OK', 'Never']);
  });
});
