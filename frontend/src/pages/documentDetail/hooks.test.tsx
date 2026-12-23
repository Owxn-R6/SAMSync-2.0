import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { RoleName } from '../../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const apiJson = vi.fn();
const fetchWithFallback = vi.fn();
vi.mock('../../api/client', () => ({ apiJson, fetchWithFallback }));

const { useDocumentSnapshots } = await import('./useDocumentSnapshots');
const { usePublishedTemplates } = await import('./usePublishedTemplates');
const { useSaveShortcut } = await import('../../hooks/useSaveShortcut');

const flush = () => act(async () => {});

describe('documentDetail hooks', () => {
  let root: Root;
  beforeEach(() => {
    root = createRoot(document.createElement('div'));
    apiJson.mockReset();
    fetchWithFallback.mockReset();
  });
  afterEach(() => act(() => root.unmount()));

  it('useDocumentSnapshots loads, reloads, and survives the API failing', async () => {
    let api!: ReturnType<typeof useDocumentSnapshots>;
    const Probe = ({ id }: { id?: string }) => {
      api = useDocumentSnapshots(id, 'Admin');
      return null;
    };
    apiJson.mockResolvedValueOnce([{ id: 's1' }]);
    act(() => root.render(<Probe id="d 1" />));
    expect(api.snapshotsLoading).toBe(true);
    await flush();
    expect(apiJson).toHaveBeenCalledWith('/documents/d%201/snapshots', 'Admin');
    expect(api.snapshots).toEqual([{ id: 's1' }]);
    expect(api.snapshotsLoading).toBe(false);

    apiJson.mockRejectedValueOnce(new Error('offline'));
    await act(() => api.loadSnapshots());
    expect(api.snapshots).toEqual([{ id: 's1' }]);
    expect(api.snapshotsLoading).toBe(false);

    apiJson.mockResolvedValueOnce('not a list');
    await act(() => api.loadSnapshots());
    expect(api.snapshots).toEqual([]);

    // No id: nothing to load and not stuck "loading"
    act(() => root.render(<Probe />));
    await flush();
    expect(api.snapshotsLoading).toBe(false);
    expect(apiJson).toHaveBeenCalledTimes(3);
  });

  it('usePublishedTemplates keeps only a list and ignores a reply after the role changed', async () => {
    let templates: unknown[] = [];
    const Probe = ({ role }: { role: RoleName }) => {
      templates = usePublishedTemplates(role);
      return null;
    };
    let resolveFirst!: (v: unknown) => void;
    fetchWithFallback
      .mockReturnValueOnce(new Promise((r) => (resolveFirst = r)))
      .mockResolvedValueOnce({ data: [{ id: 't2' }] });
    act(() => root.render(<Probe role="Admin" />));
    act(() => root.render(<Probe role="Lead" />));
    await flush();
    expect(templates).toEqual([{ id: 't2' }]);
    await act(async () => resolveFirst({ data: [{ id: 'stale' }] }));
    expect(templates).toEqual([{ id: 't2' }]);
  });

  it('useSaveShortcut saves on Ctrl+S / Cmd+S only while enabled', () => {
    const save = vi.fn();
    const Probe = ({ enabled }: { enabled: boolean }) => {
      useSaveShortcut(enabled, save);
      return null;
    };
    const press = (init: KeyboardEventInit) => {
      const e = new KeyboardEvent('keydown', { cancelable: true, ...init });
      window.dispatchEvent(e);
      return e.defaultPrevented;
    };
    act(() => root.render(<Probe enabled={false} />));
    expect(press({ key: 's', ctrlKey: true })).toBe(false);
    act(() => root.render(<Probe enabled />));
    expect(press({ key: 'S', ctrlKey: true })).toBe(true);
    expect(press({ key: 's', metaKey: true })).toBe(true);
    expect(press({ key: 's' })).toBe(false);
    expect(save).toHaveBeenCalledTimes(2);
  });
});
