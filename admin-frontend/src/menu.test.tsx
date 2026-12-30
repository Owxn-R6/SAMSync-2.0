import { act, useEffect } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from './api/adminApi';
import { DataModeCard } from './components/DataModeCard';
import { Layout } from './components/Layout';
import { ENTRIES, searchNav } from './components/nav';
import { TabPanel, Tabs } from './components/Tabs';
import { useTabParam } from './hooks/useTabParam';
import { AutomationPage } from './pages/AutomationPage';
import { ListsPage } from './pages/ListsPage';
import { SettingsPage } from './pages/SettingsPage';
import { AuthMeResponse } from './types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('./api/adminApi', () => ({ adminApi: { get: vi.fn(() => new Promise(() => undefined)), put: vi.fn() } }));

let root: Root;
let url = '';

function Address() {
  const l = useLocation();
  useEffect(() => {
    url = l.pathname + l.search + l.hash;
  });
  return null;
}

async function show(path: string, node: React.ReactNode) {
  const host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  await act(async () =>
    root.render(
      <MemoryRouter initialEntries={[path]}>
        {node}
        <Address />
      </MemoryRouter>
    )
  );
  return host;
}

const me = { id: 'u1', fullName: 'Ann Lee', email: 'ann@example.test', role: 'Admin' } as AuthMeResponse;
const layout = (
  <Routes>
    <Route element={<Layout me={me} health={null} pendingRequests={2} onLogout={async () => {}} />}>
      <Route path="*" element={<p>page</p>} />
    </Route>
  </Routes>
);
const toggle = (host: HTMLElement, label: string) =>
  [...host.querySelectorAll<HTMLButtonElement>('.nav-group-toggle')].find((b) => b.textContent === label)!;
const click = (el: Element) => act(async () => (el as HTMLElement).click());
const type = (input: HTMLInputElement, value: string) =>
  act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
const press = (el: EventTarget, key: string, more: KeyboardEventInit = {}) =>
  act(async () => void el.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, ...more })));

afterEach(() => {
  act(() => root.unmount());
  localStorage.clear();
  document.body.innerHTML = '';
});

describe('menu', () => {
  it('opens the group of the current page, remembers groups and the fold', async () => {
    let host = await show('/scheduled-jobs', layout);
    expect(toggle(host, 'Automation').getAttribute('aria-expanded')).toBe('true');
    expect(toggle(host, 'People').getAttribute('aria-expanded')).toBe('false');
    expect(host.querySelector('[aria-current=page]')?.textContent).toBe('Scheduled jobs');
    expect(document.title).toBe('Scheduled jobs — Admin console');
    // A closed group still shows the waiting requests, and they link to their tab
    expect(host.querySelector('.nav-badge')?.getAttribute('href')).toBe('/users?tab=requests');

    await click(toggle(host, 'People'));
    await click(host.querySelector('[aria-label="Collapse menu"]')!);
    act(() => root.unmount());
    document.body.innerHTML = '';
    host = await show('/', layout);
    expect(host.querySelector('.sidebar')?.classList).toContain('collapsed');
    await click(host.querySelector('[aria-label="Expand menu"]')!);
    expect(toggle(host, 'People').getAttribute('aria-expanded')).toBe('true');
  });

  it('searches pages, tabs and cards, from Ctrl+K to Enter', async () => {
    expect(searchNav('retention').map((e) => e.to)).toEqual(['/settings#retention']);
    expect(searchNav('automation job').map((e) => e.to)).toEqual(['/scheduled-jobs', '/scheduled-jobs?tab=history']);
    expect(searchNav('run history')[0].to).toBe('/scheduled-jobs?tab=history');
    expect(searchNav('server monitor').map((e) => e.to)).toEqual(['/connections?tab=server-monitor']);
    expect(searchNav('  ')).toEqual([]);

    const host = await show('/', layout);
    const input = host.querySelector<HTMLInputElement>('[aria-label="Search pages and settings"]')!;
    await press(window, 'k', { ctrlKey: true });
    await act(async () => new Promise((r) => setTimeout(r)));
    expect(document.activeElement).toBe(input);
    await type(input, 'playbooks');
    await press(input, 'Enter');
    expect(url).toBe('/lists#playbooks');
    expect(toggle(host, 'Content & lists').getAttribute('aria-expanded')).toBe('true');
  });

  it('has a card on the page for every #id the search offers', async () => {
    for (const [path, page] of [['/settings', <SettingsPage />], ['/lists', <ListsPage />]] as const) {
      const host = await show(path, page);
      const ids = ENTRIES.filter((e) => e.to.startsWith(`${path}#`)).map((e) => e.to.split('#')[1]);
      expect([...host.querySelectorAll('.anchor')].map((a) => a.id).sort()).toEqual(ids.sort());
      act(() => root.unmount());
    }
    await show('/', null);
  });
});

function Demo() {
  const [tab, setTab] = useTabParam(['one', 'two']);
  return (
    <>
      <Tabs label="Demo" active={tab} onChange={setTab} tabs={[{ id: 'one', label: 'One' }, { id: 'two', label: 'Two' }]} />
      <TabPanel tab={tab}>showing {tab}</TabPanel>
    </>
  );
}

describe('tabs', () => {
  it('reads the tab from the address and moves with the arrow keys', async () => {
    const host = await show('/x?tab=two', <Demo />);
    const tabs = [...host.querySelectorAll<HTMLButtonElement>('[role=tab]')];
    expect(host.querySelector('[role=tabpanel]')?.textContent).toBe('showing two');
    await press(tabs[1], 'ArrowRight');
    expect([url, document.activeElement]).toEqual(['/x', tabs[0]]);
    await press(tabs[0], 'End');
    expect(url).toBe('/x?tab=two');
  });
});

describe('run history', () => {
  it('sends the old Automation runs link to the Scheduled jobs tab', async () => {
    await show(
      '/automation?tab=runs',
      <Routes>
        <Route path="/automation" element={<AutomationPage onToast={() => undefined} />} />
        <Route path="*" element={null} />
      </Routes>
    );
    expect(url).toBe('/scheduled-jobs?tab=history');
  });
});

describe('data mode', () => {
  const button = (text: string) => [...document.querySelectorAll('button')].find((b) => b.textContent === text)!;
  const state = { available: true, demoConfigured: true, passwordSet: true };
  const submit = () => click(button('Unlock'));

  it('unlocks only with the password, and says why beside the box when it is wrong', async () => {
    vi.mocked(adminApi.get).mockResolvedValue({ ...state, mode: 'demo' });
    vi.mocked(adminApi.put).mockRejectedValueOnce(new Error("That's not the unlock password.")).mockResolvedValue({});
    const host = await show('/', <DataModeCard />);
    expect(host.textContent).toContain('Locked (demo)');

    await click(button('Unlock live data'));
    const input = document.querySelector<HTMLInputElement>('input[type=password]')!;
    expect(input.getAttribute('autocomplete')).toBe('off');
    expect(document.activeElement).toBe(input);
    await type(input, 'first guess');
    await submit();
    expect(host.querySelector('[role=alert]')!.textContent).toBe("That's not the unlock password.");
    expect(document.activeElement).toBe(input);
    expect(input.value).toBe('');

    await type(input, 'second guess');
    await submit();
    expect(adminApi.put).toHaveBeenLastCalledWith('/api/data-mode', { mode: 'live', password: 'second guess' });
    expect(document.querySelector('input[type=password]')).toBeNull();
  });

  it('locks in one click, and cannot unlock before a password is set', async () => {
    vi.mocked(adminApi.put).mockResolvedValue({});
    vi.mocked(adminApi.get).mockResolvedValue({ ...state, mode: 'live' });
    await show('/', <DataModeCard />);
    await click(button('Lock now'));
    expect(adminApi.put).toHaveBeenLastCalledWith('/api/data-mode', { mode: 'demo' });

    root.unmount();
    document.body.innerHTML = '';
    vi.mocked(adminApi.get).mockResolvedValue({ ...state, mode: 'demo', passwordSet: false });
    const host = await show('/', <DataModeCard />);
    expect(button('Unlock live data').disabled).toBe(true);
    expect(host.textContent).toContain('Set an unlock password first.');
  });

  it('asks for a new password twice', async () => {
    vi.mocked(adminApi.put).mockClear();
    vi.mocked(adminApi.get).mockResolvedValue({ ...state, mode: 'demo', passwordSet: false });
    const host = await show('/', <DataModeCard />);
    await click(button('Set unlock password'));
    const [next, again] = document.querySelectorAll<HTMLInputElement>('input[type=password]');
    await type(next, 'one');
    await type(again, 'two');
    await click(button('Save password'));
    expect(host.textContent).toContain("The two new passwords don't match.");
    expect(adminApi.put).not.toHaveBeenCalled();
  });

  it.each([
    ['demo', '/connections', true],
    ['unset', '/import', true],
    ['live', '/connections', false],
    ['demo', '/users', false],
  ])('on %s, %s is locked: %s', async (mode, path, locked) => {
    vi.mocked(adminApi.get).mockImplementation(() => Promise.resolve({ mode, available: true }) as never);
    const host = await show(path, layout);
    expect(host.textContent!.includes('Live data is locked')).toBe(locked);
    expect(host.querySelector('main')!.textContent!.includes('page')).toBe(!locked);
    expect(host.textContent!.includes('Live data is unlocked for everyone.')).toBe(mode === 'live');
  });
});
