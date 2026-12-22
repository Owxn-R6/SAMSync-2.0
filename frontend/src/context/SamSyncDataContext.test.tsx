import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const fetchWithFallback = vi.fn(async (_path: string, _role: string, fallback: unknown) => ({ data: fallback, fromApi: false }));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  fetchWithFallback,
}));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', authStatus: 'authenticated' }) }));

const { SamSyncDataProvider } = await import('./SamSyncDataContext');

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

  it('reloads in the background every couple of minutes and when the tab comes back into view', () => {
    expect(mappingLoads()).toBe(1);

    act(() => vi.advanceTimersByTime(2 * 60 * 1000));
    expect(mappingLoads()).toBe(2);

    act(() => document.dispatchEvent(new Event('visibilitychange')));
    expect(mappingLoads()).toBe(3);
  });
});
