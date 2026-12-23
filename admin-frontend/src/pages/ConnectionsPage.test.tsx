import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { ConnectionDataset, PlatformConnection } from '../types';
import { areaOf, groupByArea, loadView, saveView } from './connectionAreas';
import { ConnectionsPage } from './ConnectionsPage';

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

function mount(path: string) {
  vi.mocked(adminApi.get).mockImplementation(async (url: string) => {
    if (url === '/api/connections') return { connections, accounts: [] } as never;
    if (url === '/api/connections/catalog') return { datasets: [] } as never;
    if (url === '/api/connections/datasets') return { datasets } as never;
    return { datasets: [] } as never;
  });
  const host = document.createElement('div');
  document.body.appendChild(host);
  const root = createRoot(host);
  act(() =>
    root.render(
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/connections/:vendor?/:platform?" element={<ConnectionsPage onToast={() => undefined} currentUserId="admin-1" />} />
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

  it('shows all customers grouped by area and polls the enabled ones after a confirm', async () => {
    const confirm = vi.fn(() => true);
    vi.stubGlobal('confirm', confirm);
    vi.mocked(adminApi.post).mockResolvedValue({ requested: 2, succeeded: 2, failed: 0, skipped: 0 } as never);
    const { host } = mount('/connections?tab=datasets');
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
    expect(host.textContent).toContain('Poll all: 2 of 2 succeeded');
  });

  it('does nothing when the confirm is cancelled', async () => {
    vi.stubGlobal('confirm', () => false);
    const { host } = mount('/connections?tab=datasets');
    await flush();
    act(() => [...host.querySelectorAll('label')].find((l) => l.textContent === 'All customers')!.querySelector('input')!.click());
    await flush();
    await act(async () => button(host, 'Poll all now').click());
    expect(adminApi.post).not.toHaveBeenCalled();
  });
});
