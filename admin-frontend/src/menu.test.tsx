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
    expect(document.title).toBe('Scheduled jobs — Platform Admin Console');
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
  it('switches only once DEMO is typed', async () => {
    vi.mocked(adminApi.get).mockResolvedValue({ mode: 'live', available: true, demoConfigured: true });
    vi.mocked(adminApi.put).mockResolvedValue({});
    const host = await show('/', <DataModeCard />);
    const button = (text: string) => [...document.querySelectorAll('button')].find((b) => b.textContent === text)!;

    await click(button('Demo data'));
    await click(button('Cancel'));
    expect(document.querySelector('[role=dialog]')).toBeNull();

    await click(button('Demo data'));
    const input = document.querySelector<HTMLInputElement>('#confirm-word')!;
    await type(input, 'LIVE');
    expect(button('Show demo data').disabled).toBe(true);
    await type(input, 'demo');
    expect(adminApi.put).not.toHaveBeenCalled();
    await click(button('Show demo data'));
    expect(adminApi.put).toHaveBeenCalledWith('/api/data-mode', { mode: 'demo' });
    expect(host.textContent).toContain('Live data');
  });
});
