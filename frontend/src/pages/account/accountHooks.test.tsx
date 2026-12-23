import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { SupportCase } from '../../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const fetchWithFallback = vi.fn();
vi.mock('../../auth/RoleContext', () => ({ useRole: () => ({ user: { id: 'u1' } }) }));
vi.mock('../../api/client', () => ({ fetchWithFallback: (...args: unknown[]) => fetchWithFallback(...args) }));

const { useAccountCases, useHotHistory, usePeopleLists, useProductCatalog, useSaveShortcut } = await import('./accountHooks');

/** Renders a hook in a probe component; `latest()` is its most recent return value. */
function renderHook<P, R>(hook: (props: P) => R, props: P) {
  let value: R;
  const Probe = (p: { p: P }) => {
    value = hook(p.p);
    return null;
  };
  const root = createRoot(document.createElement('div'));
  const render = (next: P) => act(async () => root.render(<Probe p={next} />));
  return { render, ready: render(props), latest: () => value, unmount: () => act(() => root.unmount()) };
}

afterEach(() => fetchWithFallback.mockReset());

describe('useHotHistory', () => {
  it("keeps only this account's spells and reloads when the HOT key changes", async () => {
    fetchWithFallback.mockResolvedValue({ data: [{ accountId: 'a1', id: 'h1' }, { accountId: 'a2', id: 'h2' }], fromApi: true });
    const h = renderHook((p: { key: string }) => useHotHistory('a1', 'Admin', p.key), { key: 'k1' });
    await h.ready;
    expect(h.latest().map((x) => x.id)).toEqual(['h1']);
    await h.render({ key: 'k1' });
    expect(fetchWithFallback).toHaveBeenCalledTimes(1);
    await h.render({ key: 'k2' });
    expect(fetchWithFallback).toHaveBeenCalledTimes(2);
    h.unmount();
  });

  it('does not load without an account', async () => {
    const h = renderHook(() => useHotHistory(undefined, 'Admin', ''), {});
    await h.ready;
    expect(fetchWithFallback).not.toHaveBeenCalled();
    expect(h.latest()).toEqual([]);
    h.unmount();
  });
});

describe('usePeopleLists', () => {
  it('loads both lists and reloads them on request', async () => {
    fetchWithFallback.mockImplementation(async (endpoint: string) => ({
      data: endpoint.endsWith('intelligence-analysts') ? [{ id: '1', name: 'Ana' }] : [{ id: '2', name: 'Ito' }],
      fromApi: true,
    }));
    const h = renderHook(() => usePeopleLists('Lead'), {});
    await h.ready;
    expect(h.latest().analystNames).toEqual(['Ana']);
    expect(h.latest().itxmNames).toEqual(['Ito']);
    await act(async () => h.latest().reload());
    expect(fetchWithFallback).toHaveBeenCalledTimes(4);
    h.unmount();
  });

  it('keeps empty lists when loading fails', async () => {
    fetchWithFallback.mockRejectedValue(new Error('down'));
    const h = renderHook(() => usePeopleLists('Lead'), {});
    await h.ready;
    expect(h.latest().analystNames).toEqual([]);
    h.unmount();
  });
});

describe('useProductCatalog', () => {
  it('loads once, only after it is wanted', async () => {
    fetchWithFallback.mockResolvedValue({ data: [{ productName: 'P', productSet: 'S', productVendor: 'V' }], fromApi: true });
    const h = renderHook((p: { wanted: boolean }) => useProductCatalog(p.wanted, 'Admin'), { wanted: false });
    await h.ready;
    expect(fetchWithFallback).not.toHaveBeenCalled();
    await h.render({ wanted: true });
    expect(h.latest().productCatalog).toHaveLength(1);
    expect(h.latest().catalogError).toBe('');
    await h.render({ wanted: false });
    await h.render({ wanted: true });
    expect(fetchWithFallback).toHaveBeenCalledTimes(1);
    h.unmount();
  });

  it('reports an empty or failed load', async () => {
    fetchWithFallback.mockResolvedValue({ data: [], fromApi: false });
    const h = renderHook(() => useProductCatalog(true, 'Admin'), {});
    await h.ready;
    expect(h.latest().catalogError).toBe('The product list could not be loaded.');
    h.unmount();

    fetchWithFallback.mockRejectedValue(new Error('down'));
    const f = renderHook(() => useProductCatalog(true, 'Admin'), {});
    await f.ready;
    expect(f.latest().catalogError).toBe('The product list could not be loaded.');
    f.unmount();
  });
});

describe('useSaveShortcut', () => {
  it('calls onSave on Ctrl+S or Cmd+S only while enabled', async () => {
    const onSave = vi.fn();
    const h = renderHook((p: { enabled: boolean }) => useSaveShortcut(p.enabled, onSave), { enabled: false });
    await h.ready;
    const press = (init: KeyboardEventInit) => {
      const e = new KeyboardEvent('keydown', { cancelable: true, ...init });
      window.dispatchEvent(e);
      return e;
    };
    press({ key: 's', ctrlKey: true });
    expect(onSave).not.toHaveBeenCalled();
    await h.render({ enabled: true });
    expect(press({ key: 'S', ctrlKey: true }).defaultPrevented).toBe(true);
    press({ key: 's', metaKey: true });
    press({ key: 's' });
    expect(onSave).toHaveBeenCalledTimes(2);
    h.unmount();
    press({ key: 's', ctrlKey: true });
    expect(onSave).toHaveBeenCalledTimes(2);
  });
});

describe('useAccountCases', () => {
  const kase = (id: string, accountId: string, isActive: boolean) => ({ id, accountId, isActive, caseNumber: id }) as unknown as SupportCase;
  const cases = [kase('c1', 'a1', true), kase('c2', 'a1', false), kase('c3', 'a2', true)];

  it("hides the account's closed cases until shown", async () => {
    const h = renderHook(() => useAccountCases(cases, 'a1'), {});
    await h.ready;
    expect(h.latest().myCases.map((c) => c.id).sort()).toEqual(['c1', 'c2']);
    expect(h.latest().table.rows.map((c) => c.id)).toEqual(['c1']);
    await act(async () => h.latest().setShowClosed(true));
    expect(h.latest().table.rows.map((c) => c.id).sort()).toEqual(['c1', 'c2']);
    h.unmount();
  });

  it('hides vendor cases until shown, counting the hidden open ones (#419)', async () => {
    window.localStorage.clear();
    const vendor = { ...kase('v1', 'a1', true), isVendorCase: true } as SupportCase;
    const closedVendor = { ...kase('v2', 'a1', false), isVendorCase: true } as SupportCase;
    const h = renderHook(() => useAccountCases([...cases, vendor, closedVendor], 'a1'), {});
    await h.ready;
    expect(h.latest().table.rows.map((c) => c.id)).toEqual(['c1']);
    expect(h.latest().vendorHidden).toBe(1);
    await act(async () => h.latest().setShowVendor(true));
    expect(h.latest().table.rows.map((c) => c.id).sort()).toEqual(['c1', 'v1']);
    expect(h.latest().vendorHidden).toBe(0);
    expect(window.localStorage.getItem('samsync_show_vendor_cases:u1')).toBe('1');
    h.unmount();
  });
});
