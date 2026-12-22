import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const fetchWithFallback = vi.fn(async (_path: string, _role: string, fallback: unknown) => ({ data: fallback, fromApi: false }));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  fetchWithFallback,
}));
let authStatus = 'authenticated';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', authStatus }) }));

const { SamSyncDataProvider, useSamSyncData } = await import('./SamSyncDataContext');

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

  it('reloads in the background every couple of minutes and when the tab comes back into view', () => {
    expect(mappingLoads()).toBe(1);

    act(() => vi.advanceTimersByTime(2 * 60 * 1000));
    expect(mappingLoads()).toBe(2);

    act(() => document.dispatchEvent(new Event('visibilitychange')));
    expect(mappingLoads()).toBe(3);
  });
});

describe('SamSyncDataProvider when loading fails', () => {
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
    serve('/cases');
    await mount();
    expect(api.accounts).toEqual([{ id: '/accounts' }]);
    expect(api.cases).toEqual([]);
    expect(api.loadError).toBe('load');

    serve(null);
    await act(async () => api.retryLoad());
    expect(api.cases).toEqual([{ id: '/cases' }]);
    expect(api.loadError).toBeNull();
    expect(window.localStorage.getItem('samsync_workspace_data_v2')).toBeNull();

    serve('/cases');
    await act(async () => api.retryLoad());
    expect(api.cases).toEqual([{ id: '/cases' }]);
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
