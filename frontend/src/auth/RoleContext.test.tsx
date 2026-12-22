import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useRole } from './RoleContext';
import { RoleProvider } from './RoleProvider';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('signing out', () => {
  let root: Root;
  let api: ReturnType<typeof useRole>;
  const Probe = () => {
    api = useRole();
    return null;
  };
  const cache = () => {
    window.localStorage.setItem('samsync_workspace_data_v2', '{}');
    window.localStorage.setItem('samsync_page_studio_v1', '{}');
    window.localStorage.setItem('samsync_theme', 'dark');
  };
  const expectOnlyPreferences = () => {
    expect(window.localStorage.getItem('samsync_workspace_data_v2')).toBeNull();
    expect(window.localStorage.getItem('samsync_page_studio_v1')).toBeNull();
    expect(window.localStorage.getItem('samsync_theme')).toBe('dark');
  };

  beforeEach(async () => {
    cache();
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ role: 'Admin' }), { status: 200 })));
    await act(async () => {
      root = createRoot(document.createElement('div'));
      root.render(<RoleProvider><Probe /></RoleProvider>);
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    vi.unstubAllGlobals();
    window.localStorage.clear();
  });

  it('removes cached customer data at startup, on sign-out and when the session expires', async () => {
    expectOnlyPreferences();

    cache();
    await act(() => api.logout());
    expectOnlyPreferences();

    cache();
    act(() => void window.dispatchEvent(new CustomEvent('samsync:unauthorized')));
    expectOnlyPreferences();
  });
});
