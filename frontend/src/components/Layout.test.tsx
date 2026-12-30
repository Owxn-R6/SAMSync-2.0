import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let permissions: string[] = [];
let signedIn = false;
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'ReadOnly', currentUserName: 'Sam', can: (p: string) => permissions.includes(p), authStatus: 'authenticated', isAuthenticatedMode: signedIn }),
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
const { forgetDataMode } = await import('../api/dataMode');
const { fetchWithTimeout } = await import('../api/client');

describe('Layout', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    localStorage.clear();
    permissions = [];
    signedIn = false;
    forgetDataMode();
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false }));
    vi.stubGlobal('scrollTo', vi.fn());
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

  const links = () => [...container.querySelectorAll('.nav-list a')].map((a) => a.getAttribute('href'));
  const fold = (label: string) =>
    [...container.querySelectorAll<HTMLButtonElement>('.nav-group-toggle')].find((b) => b.title === label);
  const redraw = () => {
    act(() => root.unmount());
    root = createRoot(container);
    act(() => root.render(<MemoryRouter><Layout /></MemoryRouter>));
  };
  const top = ['/', '/accounts', '/cases', '/hot', '/consultancy', '/documents', '/calendar'];

  it('shows the top pages, with the groups folded', () => {
    expect(links()).toEqual(top);
    expect(fold('Insights')!.getAttribute('aria-expanded')).toBe('false');
    act(() => fold('Insights')!.click());
    expect(links()).toEqual([...top, '/reporting', '/estate-health', '/problems', '/releases']);
  });

  it('remembers an unfolded group and the folded menu', () => {
    act(() => fold('Insights')!.click());
    click('[aria-label="Collapse sidebar navigation"]');
    redraw();
    expect(fold('Insights')!.getAttribute('aria-expanded')).toBe('true');
    expect(container.querySelector('.sidebar')!.classList.contains('collapsed')).toBe(true);
  });

  it('unfolds a group for the page you are on, and marks it as current', () => {
    act(() => fold('Insights')!.click());
    click('a.nav-item[href="/problems"]');
    act(() => fold('Insights')!.click());
    redraw(); // back on Home: folded as it was left
    expect(fold('Insights')!.getAttribute('aria-expanded')).toBe('false');
    act(() => root.unmount());
    root = createRoot(container);
    act(() => root.render(<MemoryRouter initialEntries={['/problems']}><Layout /></MemoryRouter>));
    expect(fold('Insights')!.getAttribute('aria-expanded')).toBe('true');
    expect(container.querySelector('[aria-current="page"]')!.getAttribute('href')).toBe('/problems');
  });

  it('keeps the phone drawer open while unfolding a group', () => {
    open();
    act(() => fold('Insights')!.click());
    expect(isOpen()).toBe(true);
  });

  const lead = ['dataquality:read', 'mappings:write', 'calendar:manage'];
  it.each([
    ['Admin', [...lead, 'mailing:export'], ['/mappings', '/data-quality', '/mailing-list', '/calendar-admin']],
    ['Lead', lead, ['/mappings', '/data-quality', '/calendar-admin']],
    ['Support and CJT', ['mappings:write'], ['/mappings']],
    ['Consultant and ReadOnly', [], []],
  ])('Admin group for %s', (_role, can, pages) => {
    permissions = can;
    redraw();
    expect(!!fold('Admin')).toBe(pages.length > 0);
    if (fold('Admin')) act(() => fold('Admin')!.click());
    expect(links()).toEqual([...top, ...pages]);
  });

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

  it('scrolls to the top when the page changes', () => {
    vi.mocked(window.scrollTo).mockClear();
    click('a.nav-item[href="/cases"]');
    expect(window.scrollTo).toHaveBeenCalledWith(0, 0);
  });

  it('shows the menu highlight only when the page is in the menu', () => {
    const pill = () => container.querySelector<HTMLElement>('.nav-pill')!;
    expect(pill().hidden).toBe(false);
    click('a.nav-item[href="/cases"]');
    expect(pill().hidden).toBe(false);
    // Last, so it never counts as the first heading or link in the menu
    expect(pill().nextElementSibling).toBeNull();
  });

  it('says live data is unlocked, with the lock link for Admins only, and no notice on demo', async () => {
    signedIn = true;
    const health = (dataSource: string) => vi.fn().mockResolvedValue({ ok: true, json: async () => ({ dataSource, adminConsoleUrl: 'https://admin.example.test' }) });
    const notice = () => container.querySelector('.live-data-notice');
    const ask = () => act(async () => void window.dispatchEvent(new Event('online')));

    vi.stubGlobal('fetch', health('live'));
    await ask();
    expect(notice()!.textContent).toBe('Live data is unlocked');

    permissions = ['users:manage'];
    await ask();
    redraw();
    await ask();
    expect(notice()!.querySelector('a')!.getAttribute('href')).toBe('https://admin.example.test/settings#data-mode');
    expect(notice()!.querySelector('button')).toBeNull();
  });

  it('never says Live before the mode is known, and shows the demo bar with the first rows', async () => {
    signedIn = true;
    redraw(); // the health check says nothing here
    const pill = () => container.querySelector('.sidebar-live')!;
    expect(pill().textContent).not.toContain('Live');
    expect(pill().querySelector('.dot-green')).toBeNull();

    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, status: 200, headers: new Headers({ 'X-SamSync-Data-Mode': 'demo' }) }));
    await act(async () => void (await fetchWithTimeout('/api/accounts', {})));
    expect(pill().textContent).toBe('Demo');
    expect(container.querySelector('.demo-data-banner')!.textContent).toContain('Demo data');
  });

  it('says Demo, not Live, while the API is serving demo data', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ dataSource: 'demo' }) }));
    await act(async () => void window.dispatchEvent(new Event('online')));
    expect(container.querySelector('.sidebar-live')!.textContent).toBe('Demo');
  });

  it('navigates to /help from the Help nav link and updates the page title', () => {
    click('a.nav-item[href="/help"]');
    expect(document.title).toBe('Help — Sync');
  });
});
