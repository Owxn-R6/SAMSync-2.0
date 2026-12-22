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
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', authStatus: 'authenticated' }) }));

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

describe('SamSyncDataProvider failed saves', () => {
  it('rejects and leaves the data as it was', async () => {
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
