import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const rejected = async () => {
  throw new Error('Server said no');
};
const fetchWithFallback = vi.fn(async (_path: string, _role: string, fallback: unknown) => ({ data: fallback, fromApi: false }));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  fetchWithFallback,
  putWithFallback: rejected,
  postWithFallback: rejected,
  deleteWithFallback: rejected,
}));
let authStatus = 'authenticated';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', authStatus }) }));

const { SamSyncDataProvider } = await import('./SamSyncDataProvider');
const { useSamSyncData } = await import('./SamSyncDataContext');

describe('SamSyncDataProvider', () => {
  let container: HTMLDivElement;
  let root: Root;
  const mappingLoads = () => fetchWithFallback.mock.calls.filter(([path]) => path === '/mappings').length;

  beforeEach(() => {
    vi.useFakeTimers();
    fetchWithFallback.mockClear();
    container = document.createElement('div');
    root = createRoot(container);
    act(() => root.render(<SamSyncDataProvider>{null}</SamSyncDataProvider>));
  });

  afterEach(() => {
    act(() => root.unmount());
    vi.useRealTimers();
  });

  it('leaves servers to the Snow Servers tab and no longer asks for bugs or features', () => {
    const paths = fetchWithFallback.mock.calls.map(([path]) => path);
    expect(paths.filter((p) => ['/servers', '/bugs', '/features'].includes(p))).toEqual([]);
  });

  it('does not download documents again on a background refresh', async () => {
    fetchWithFallback.mockImplementation(async (_path: string, _role: string, fallback: unknown) => ({ data: fallback, fromApi: true }));
    await act(async () => root.render(<SamSyncDataProvider key="docs">{null}</SamSyncDataProvider>));
    fetchWithFallback.mockClear();

    await act(async () => vi.advanceTimersByTime(2 * 60 * 1000));
    expect(mappingLoads()).toBe(1);
    expect(fetchWithFallback.mock.calls.filter(([path]) => path === '/documents')).toEqual([]);
  });

  it('keeps older closed cases fetched on demand through a background refresh', async () => {
    const open = { id: 'open', accountId: 'a1', isActive: true, openedAt: '2026-12-01' };
    const old = { id: 'old', accountId: 'a1', isActive: false, openedAt: '2020-01-01' };
    const other = { id: 'other', accountId: 'a2', isActive: true, openedAt: '2026-11-01' };
    fetchWithFallback.mockImplementation(async (path: string, _role: string, fallback: unknown) => {
      if (path === '/cases?closedSinceDays=90') return { data: [open, other], fromApi: true };
      if (path === '/cases?accountId=a1') return { data: [open, old], fromApi: true };
      return { data: fallback, fromApi: false };
    });
    let ctx!: ReturnType<typeof useSamSyncData>;
    const Probe = () => {
      ctx = useSamSyncData();
      return null;
    };
    await act(async () => root.render(<SamSyncDataProvider key="probe"><Probe /></SamSyncDataProvider>));
    const ids = () => ctx.cases.map((c) => c.id);

    await act(() => ctx.loadClosedCases('a1'));
    expect(ids()).toEqual(['open', 'other', 'old']);

    await act(async () => vi.advanceTimersByTime(2 * 60 * 1000));
    expect(ids()).toEqual(['open', 'other', 'old']);
  });

  it('reloads in the background every couple of minutes and when the tab comes back into view', () => {
    expect(mappingLoads()).toBe(1);

    act(() => vi.advanceTimersByTime(2 * 60 * 1000));
    expect(mappingLoads()).toBe(2);

    act(() => document.dispatchEvent(new Event('visibilitychange')));
    expect(mappingLoads()).toBe(3);
  });
});

describe('SamSyncDataProvider failed saves', () => {
  // An earlier test (#198) leaves its own API answers in place, and this one switches to Local Demo Mode
  beforeEach(() => {
    fetchWithFallback.mockImplementation(async (_path: string, _role: string, fallback: unknown) => ({ data: fallback, fromApi: false }));
  });
  afterEach(() => {
    authStatus = 'authenticated';
  });

  it('rejects and leaves the data as it was', async () => {
    // Sample data to edit: since #215 a signed-in user starts with none
    authStatus = 'local_demo';
    let api!: ReturnType<typeof useSamSyncData>;
    const Probe = () => {
      api = useSamSyncData();
      return null;
    };
    const root = createRoot(document.createElement('div'));
    act(() => root.render(<SamSyncDataProvider><Probe /></SamSyncDataProvider>));
    const { cases, tasks, mappings, notes } = api;

    await act(async () => {
      await expect(api.updateCase({ ...cases[0], shortDescription: 'Changed' })).rejects.toThrow('Server said no');
      await expect(api.upsertTask({ ...tasks[0], status: 'Completed' })).rejects.toThrow('Server said no');
      await expect(api.upsertTask({ ...tasks[0], id: 'new' })).rejects.toThrow('Server said no');
      await expect(api.updateMapping(mappings[0].id, '')).rejects.toThrow('Server said no');
      await expect(api.deleteNote(notes[0].id)).rejects.toThrow('Server said no');
    });

    expect(api.cases).toEqual(cases);
    expect(api.tasks).toEqual(tasks);
    expect(api.mappings).toEqual(mappings);
    expect(api.notes).toEqual(notes);
    act(() => root.unmount());
  });
});

describe('SamSyncDataProvider when loading fails', () => {
  const CASES = '/cases?closedSinceDays=90'; // #198 loads open and recently closed cases
  let api: ReturnType<typeof useSamSyncData>;
  let root: Root;
  const Probe = () => {
    api = useSamSyncData();
    return null;
  };
  const mount = () =>
    act(async () => {
      root = createRoot(document.createElement('div'));
      root.render(<SamSyncDataProvider><Probe /></SamSyncDataProvider>);
    });
  const serve = (failing: string | null) =>
    fetchWithFallback.mockImplementation(async (path: string) => {
      if (path === failing) throw new Error('API error 500');
      return { data: [{ id: path }], fromApi: true };
    });

  afterEach(() => {
    act(() => root.unmount());
    authStatus = 'authenticated';
    window.localStorage.clear();
  });

  it('shows no sample or cached records to a signed-in user, and keeps none in the browser', async () => {
    window.localStorage.setItem('samsync_workspace_data_v2', JSON.stringify({ accounts: [{ id: 'old' }], projects: [] }));
    fetchWithFallback.mockImplementation(async () => {
      throw new Error('API error 500');
    });
    await mount();

    expect(api.accounts).toEqual([]);
    expect(api.loadError).toBe('load');
    expect(api.loading).toBe(false);
  });

  it('keeps what did load, and Retry clears the error', async () => {
    serve(CASES);
    await mount();
    expect(api.accounts).toEqual([{ id: '/accounts' }]);
    expect(api.cases).toEqual([]);
    expect(api.loadError).toBe('load');

    serve(null);
    await act(async () => api.retryLoad());
    expect(api.cases).toEqual([{ id: CASES }]);
    expect(api.loadError).toBeNull();
    expect(window.localStorage.getItem('samsync_workspace_data_v2')).toBeNull();

    serve(CASES);
    await act(async () => api.retryLoad());
    expect(api.cases).toEqual([{ id: CASES }]);
    expect(api.loadError).toBe('refresh');
  });

  it('keeps sample data in Local Demo Mode', async () => {
    authStatus = 'local_demo';
    fetchWithFallback.mockImplementation(async (_path: string, _role: string, fallback: unknown) => ({ data: fallback, fromApi: false }));
    await mount();

    expect(api.accounts.length).toBeGreaterThan(0);
    expect(api.loadError).toBeNull();
  });
});
