import axe from 'axe-core';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { expect, it, vi } from 'vitest';
import { adminApi } from './api/adminApi';
import { Layout } from './components/Layout';
import { AuthMeResponse } from './types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('./api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('./api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() },
}));

// Issue #143: every answer is an empty list that also has an empty list under any name, so each page shows its empty state
const empty = (): unknown => new Proxy([], { get: (t, k) => (k in t ? t[k as keyof typeof t] : typeof k === 'string' ? empty() : undefined) });
vi.mocked(adminApi.get).mockImplementation(async () => empty() as never);

const me = { id: 'u1', fullName: 'Ann Lee', email: 'ann@example.test', role: 'Admin' } as AuthMeResponse;
const toast = () => undefined;
const { OverviewPage } = await import('./pages/OverviewPage');
const { UsersPage } = await import('./pages/UsersPage');
const { ApiClientsPage } = await import('./pages/ApiClientsPage');
const { AutomationPage } = await import('./pages/AutomationPage');
const { ScheduledJobsPage } = await import('./pages/ScheduledJobsPage');
const { ConnectionsPage } = await import('./pages/ConnectionsPage');
const { ImportPage } = await import('./pages/ImportPage');
const { SettingsPage } = await import('./pages/SettingsPage');
const { ListsPage } = await import('./pages/ListsPage');
const { AuditLogPage } = await import('./pages/AuditLogPage');
const { DocsPage } = await import('./pages/DocsPage');

it.each([
  ['overview', '/', <OverviewPage health={null} onRefreshGlobal={async () => {}} />],
  ['users', '/users', <UsersPage currentUserId="u1" onToast={toast} onRequestsChanged={async () => {}} />],
  ['API access', '/api-clients', <ApiClientsPage onToast={toast} />],
  ['automation', '/automation', <AutomationPage onToast={toast} />],
  ['scheduled jobs', '/scheduled-jobs', <ScheduledJobsPage onToast={toast} />],
  ['connections', '/connections', <ConnectionsPage onToast={toast} currentUserId="u1" />],
  ['server monitor', '/connections?tab=server-monitor', <ConnectionsPage onToast={toast} currentUserId="u1" syncUrl="https://sync.example.com" />],
  ['import', '/import', <ImportPage onToast={toast} />],
  ['settings', '/settings', <SettingsPage />],
  ['lists and templates', '/lists', <ListsPage />],
  ['audit log', '/audit', <AuditLogPage onToast={toast} />],
  ['documentation', '/docs', <DocsPage health={null} onToast={toast} />],
])('%s page passes axe (WCAG 2.1 AA)', async (_name, path, page) => {
  const host = document.body.appendChild(document.createElement('div'));
  const root = createRoot(host);
  await act(async () =>
    root.render(
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route element={<Layout me={me} health={null} pendingRequests={0} onLogout={async () => {}} />}>
            <Route path={path} element={page} />
          </Route>
        </Routes>
      </MemoryRouter>
    )
  );
  expect(host.textContent).not.toContain('Something went wrong');
  const results = await axe.run(host, {
    runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
    // jsdom does no layout, so contrast is checked from the colour names in contrast.test.ts
    rules: { 'color-contrast': { enabled: false } },
  });
  expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' ')}`)).toEqual([]);
  act(() => root.unmount());
  host.remove();
});
