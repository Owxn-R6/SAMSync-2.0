import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { beforeEach, expect, it, vi } from 'vitest';
import { useOpenFromLink, type OpenFromLink } from './useOpenFromLink';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const allowed = { can: true };
const account = (id: string, name: string) => ({ id, name, platform: 'Snow Atlas', platformLocation: '', renewalDate: '2027-01-01', customerType: 'Platform' });
const data = { accounts: [] as unknown[], renewals: [], cases: [], users: [], projects: [], documents: [], addAccount: vi.fn(), addProject: vi.fn(), addDocument: vi.fn(), upsertTask: vi.fn() };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', user: null, currentUserName: 'A', can: (p: string) => allowed.can || !p.endsWith(':write') }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../api/client', async (orig) => ({
  ...(await orig()),
  apiJson: async () => [],
  fetchWithFallback: async (_e: string, _r: string, fallback: unknown) => ({ fromApi: true, data: fallback }),
}));

const Where = () => {
  const l = useLocation();
  return <p data-testid="where">{l.pathname + l.search + l.hash}</p>;
};
async function show(Page: React.FC, url: string) {
  document.body.innerHTML = '<div></div>';
  const el = document.body.firstElementChild!, root = createRoot(el);
  const draw = () => act(async () => root.render(<MemoryRouter initialEntries={[url]}><Page /><Where /></MemoryRouter>));
  await draw();
  return { el, draw };
}
beforeEach(() => {
  allowed.can = true;
  data.accounts = [account('a1', 'Acme'), account('a2', 'Birch')];
});

it('opens once, when the page is ready, and leaves the address clean', async () => {
  const opened: OpenFromLink[] = [], ready = { yes: false };
  const Page = () => {
    useOpenFromLink(() => ready.yes, (l) => opened.push(l));
    return null;
  };
  const { draw } = await show(Page, '/x?tab=plan&new=contact&account=a1#Acme%20%26%20Sons');
  expect(opened).toEqual([]);
  ready.yes = true;
  await draw();
  await draw();
  expect(opened).toEqual([{ what: 'contact', accountId: 'a1', name: 'Acme & Sons' }]);
  expect(document.querySelector('[data-testid=where]')?.textContent).toBe('/x?tab=plan');
});

it('does nothing without ?new, and copes with a broken name', async () => {
  const opened: string[] = [];
  const Page = () => {
    useOpenFromLink(() => true, (l) => opened.push(l.name));
    return null;
  };
  await show(Page, '/x?account=a1#Acme');
  expect(opened).toEqual([]);
  await show(Page, '/x?new=1#%E0%A4%A');
  expect(opened).toEqual(['']);
});

it('starts a new customer with the name from the link, and saves nothing', async () => {
  const { AccountsPage } = await import('../pages/AccountsPage');
  const { el } = await show(AccountsPage, '/accounts?new=1#New%20%3Cb%3ECo');
  expect(el.querySelector<HTMLInputElement>('#new-acc-name')?.value).toBe('New <b>Co');
  expect(data.addAccount).not.toHaveBeenCalled();
  allowed.can = false;
  const { el: view } = await show(AccountsPage, '/accounts?new=1#New');
  expect(view.querySelector('#new-acc-name')).toBeNull();
});

it('starts a project and a document for the customer in the link, never for somebody else', async () => {
  const { ConsultancyPage } = await import('../pages/ConsultancyPage');
  const project = await show(ConsultancyPage, '/consultancy?new=1&account=a2');
  expect(project.el.querySelector('[role=dialog]')?.innerHTML).toContain('Birch');
  expect((await show(ConsultancyPage, '/consultancy?new=1&account=gone')).el.querySelector('[role=dialog]')).toBeNull();
  const { DocumentsPage } = await import('../pages/DocumentsPage');
  const doc = await show(DocumentsPage, '/documents?new=1&account=a2');
  expect([...doc.el.querySelectorAll<HTMLInputElement>('[role=dialog] input')].some((i) => i.value.startsWith('Birch'))).toBe(true);
  expect(data.addProject).not.toHaveBeenCalled();
  expect(data.addDocument).not.toHaveBeenCalled();
});
