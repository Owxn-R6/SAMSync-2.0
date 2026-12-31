// @vitest-environment jsdom
import axe from 'axe-core';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const account = { id: 'a1', name: 'First Co', customerType: 'Direct', platform: 'SAM', platformLocation: 'Cloud', accountManager: '', itxmSpecialist: '' };
const caseRecord = {
  id: 'c1', accountId: 'a1', accountName: 'First Co', caseNumber: 'CS1', contactName: '', assignedUser: '', priority: 'P2',
  state: 'Open', isActive: true, isVendorCase: false, shortDescription: 'Broken', description: '', closeNotes: '',
  openedAt: '2026-12-01', caseSource: 'ServiceNow',
};
// Anything a page asks for that is not listed here is an empty list, the same one each time so effects don't loop
const data = new Proxy<Record<string, unknown>>(
  { cases: [caseRecord], accounts: [account], health: {}, loadClosedCases: () => Promise.resolve(), loadServers: () => Promise.resolve(), allCasesLoaded: true },
  { get: (target, key: string) => (target[key] ??= []) }
);
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ can: () => true, role: 'Admin', currentUserName: 'Sam' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../context/PageContentContext', () => ({
  usePageContent: () => ({ getOverride: () => undefined }),
  useOptionalPageOverride: () => undefined,
}));
vi.mock('../components/CaseAiSummaryPanel', () => ({ CaseAiSummaryPanel: () => null }));
vi.mock('../components/CommentThread', () => ({ CommentThread: () => null }));
vi.mock('../api/client', () => ({
  apiJson: (path: string) =>
    Promise.resolve(
      path === '/data-quality' ? { checks: [] }
      : path.endsWith('/quarterly/sections') ? { sections: [], short: false }
      : path.startsWith('/reports/quarterly') ? { quarters: [], headlines: [], insights: [], sections: [] }
      : []
    ),
  fetchWithFallback: () => Promise.resolve({ data: [] }),
}));

const { CaseDetailPage } = await import('./CaseDetailPage');
const { CasesPage } = await import('./CasesPage');
const { AccountsPage } = await import('./AccountsPage');
const { AccountDetailPage } = await import('./AccountDetailPage');
const { DocumentsPage } = await import('./DocumentsPage');
const { TasksPage } = await import('./TasksPage');
const { ConsultancyPage } = await import('./ConsultancyPage');
const { ProblemsPage } = await import('./ProblemsPage');
const { HotCustomersPage } = await import('./HotCustomersPage');
const { DataQualityPage } = await import('./DataQualityPage');
const { CalendarPage } = await import('./CalendarPage');
const { ProductReleasesPage } = await import('./ProductReleasesPage');
const { HomePage } = await import('./HomePage');
const { ReportingPage } = await import('./ReportingPage');
const { HelpPage } = await import('./HelpPage');

it.each([
  ['case', '/cases/:id', '/cases/c1', CaseDetailPage],
  ['case list', '/cases', '/cases', CasesPage],
  ['account list', '/accounts', '/accounts', AccountsPage],
  ['account', '/accounts/:id', '/accounts/a1', AccountDetailPage],
  ['documents', '/documents', '/documents', DocumentsPage],
  ['tasks', '/tasks', '/tasks', TasksPage],
  ['consultancy', '/consultancy', '/consultancy', ConsultancyPage],
  ['problems', '/problems', '/problems', ProblemsPage],
  ['hot customers', '/hot', '/hot', HotCustomersPage],
  ['data quality', '/data-quality', '/data-quality', DataQualityPage],
  ['calendar', '/calendar', '/calendar', CalendarPage],
  ['releases', '/releases', '/releases', ProductReleasesPage],
  ['home', '/', '/', HomePage],
  ['reporting', '/reporting', '/reporting', ReportingPage],
  ['help', '/help', '/help', HelpPage],
])('%s page passes axe (WCAG 2.1 AA) and has one h1', async (_name, path, url, Page) => {
  const main = document.body.appendChild(document.createElement('main'));
  const root = createRoot(main);
  await act(async () =>
    root.render(
      <MemoryRouter initialEntries={[url]}>
        <Routes>
          <Route path={path} element={<Page />} />
        </Routes>
      </MemoryRouter>
    )
  );
  expect(main.querySelectorAll('h1')).toHaveLength(1);
  const results = await axe.run(main, {
    runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
    // jsdom does no layout, so contrast cannot be measured here
    rules: { 'color-contrast': { enabled: false } },
  });
  expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' ')}`)).toEqual([]);
  act(() => root.unmount());
  main.remove();
});
