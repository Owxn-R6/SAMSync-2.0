import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'ReadOnly', currentUserName: 'Sam', can: () => false, authStatus: 'authenticated' }),
}));
vi.mock('../context/PageContentContext', () => ({
  usePageContent: () => ({ customPages: [], getOverride: () => undefined }),
}));
vi.mock('../context/ThemeContext', () => ({ useTheme: () => ({ theme: 'dark', toggleTheme: () => {} }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => {} }) }));
vi.mock('./NotificationCenter', () => ({ NotificationCenter: () => null }));
vi.mock('./PlatformSwitcher', () => ({ PlatformSwitcher: () => null }));
vi.mock('./PageHeaderBanner', () => ({ PageOverrideBanner: () => null }));
vi.mock('../routePrefetch', () => ({ prefetchRoute: () => {} }));
// The load-failure banner (#215) reads the data context
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ loading: false, loadError: null, retryLoad: () => {} }) }));

const { Layout } = await import('./Layout');

describe('Layout phone menu', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false }));
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter>
          <Layout />
        </MemoryRouter>
      )
    );
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
  });

  const click = (selector: string) => act(() => container.querySelector<HTMLElement>(selector)!.click());
  const isOpen = () => container.querySelector('.sidebar')!.classList.contains('mobile-open');
  const open = () => click('[aria-label="Open navigation menu"]');

  it('opens, then closes on Escape', () => {
    expect(isOpen()).toBe(false);
    open();
    expect(isOpen()).toBe(true);
    act(() => void window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })));
    expect(isOpen()).toBe(false);
  });

  it('closes on navigation, including to the current page', () => {
    open();
    click('a.nav-item[href="/cases"]');
    expect(isOpen()).toBe(false);
    open();
    click('a.nav-item[href="/cases"]');
    expect(isOpen()).toBe(false);
  });
});
