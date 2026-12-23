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
const { useRecordNotes, useSamSyncData } = await import('./SamSyncDataContext');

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

  it('reloads everything in the background when the API cannot say what changed', async () => {
    expect(mappingLoads()).toBe(1);

    await act(async () => vi.advanceTimersByTime(2 * 60 * 1000));
    expect(mappingLoads()).toBe(2);

    await act(async () => document.dispatchEvent(new Event('visibilitychange')));
    expect(mappingLoads()).toBe(3);
  });
});

// Issue #181: the background refresh asks /data-versions first and fetches only the lists that changed.
describe('SamSyncDataProvider change detection', () => {
  const LISTS = 10; // notes are loaded per record since #181
  let versions: Record<string, number>;
  let failing: string | null;
  let root: Root;
  const paths = () => fetchWithFallback.mock.calls.map(([path]) => path);
  const lists = () => paths().filter((p) => p !== '/data-versions');
  const tick = () => act(async () => vi.advanceTimersByTime(2 * 60 * 1000));

  beforeEach(async () => {
    vi.useFakeTimers();
    versions = { accounts: 1, notes: 1, cases: 1 };
    failing = null;
    fetchWithFallback.mockReset();
    fetchWithFallback.mockImplementation(async (path: string) => {
      if (path === failing) throw new Error('API error 500');
      return path === '/data-versions' ? { data: { lists: { ...versions } }, fromApi: true } : { data: [], fromApi: true };
    });
    root = createRoot(document.createElement('div'));
    await act(async () => root.render(<SamSyncDataProvider>{null}</SamSyncDataProvider>));
  });

  afterEach(() => {
    act(() => root.unmount());
    vi.useRealTimers();
  });

  it('loads every list once, then over 5 idle minutes only checks for changes', async () => {
    // Before #181: 11 lists on first load (notes included) and 10 more every 2 minutes (20 in 5 minutes)
    expect(lists()).toHaveLength(LISTS);
    fetchWithFallback.mockClear();

    await act(async () => vi.advanceTimersByTime(5 * 60 * 1000));
    expect(paths()).toEqual(['/data-versions', '/data-versions']);
  });

  it('fetches only the lists that changed', async () => {
    fetchWithFallback.mockClear();
    versions.accounts = 2;
    await tick();
    expect(lists()).toEqual(['/accounts']);
  });

  it('loads notes per record, and again when notes change elsewhere', async () => {
    let api!: ReturnType<typeof useSamSyncData>;
    const Page = () => {
      api = useSamSyncData();
      useRecordNotes('Renewal', ['r1', 'r2']);
      return null;
    };
    const note = (id: string, entityId: string) => ({ id, entityType: 'Renewal', entityId, body: id });
    let answer = [note('n1', 'r1')];
    fetchWithFallback.mockImplementation(async (path: string) =>
      path === '/data-versions'
        ? { data: { lists: { ...versions } }, fromApi: true }
        : { data: path.startsWith('/notes') ? answer : [], fromApi: true }
    );
    fetchWithFallback.mockClear();
    await act(async () => root.render(<SamSyncDataProvider><Page /></SamSyncDataProvider>));
    expect(paths().filter((p) => p.startsWith('/notes'))).toEqual(['/notes?entityType=Renewal&entityId=r1&entityId=r2']);
    expect(api.notes.map((n) => n.id)).toEqual(['n1']);

    answer = [note('n2', 'r2')];
    fetchWithFallback.mockClear();
    await tick(); // nothing changed: notes aren't asked for
    expect(paths().filter((p) => p.startsWith('/notes'))).toEqual([]);

    versions.notes = 2;
    await tick();
    expect(paths().filter((p) => p.startsWith('/notes'))).toHaveLength(1);
    expect(api.notes.map((n) => n.id)).toEqual(['n2']); // n1 was deleted elsewhere
  });

  it('checks for changes, rather than reloading everything, when the tab comes back into view', async () => {
    fetchWithFallback.mockClear();
    await act(async () => document.dispatchEvent(new Event('visibilitychange')));
    expect(paths()).toEqual(['/data-versions']);
  });

  it('still revalidates every list every 10 minutes', async () => {
    fetchWithFallback.mockClear();
    await act(async () => vi.advanceTimersByTime(10 * 60 * 1000));
    expect(lists()).toHaveLength(LISTS - 1); // documents are left alone in the background
  });

  it('tries a list that failed again on the next check', async () => {
    versions.cases = 2;
    failing = '/cases?closedSinceDays=90';
    fetchWithFallback.mockClear();
    await tick();
    expect(lists()).toEqual(['/cases?closedSinceDays=90']);

    failing = null;
    fetchWithFallback.mockClear();
    await tick();
    expect(lists()).toHaveLength(LISTS - 1);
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
