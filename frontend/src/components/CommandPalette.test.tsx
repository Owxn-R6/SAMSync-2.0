import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const accounts: { id: string; name: string }[] = [];
vi.mock('./LogActivityDialog', () => ({ LogActivityDialog: ({ accountId }: { accountId: string }) => <p>log for {accountId}</p> }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    accounts, projects: [], documents: [], cases: [],
    allCasesLoaded: true, loadClosedCases: async () => {},
  }),
}));

let permissions: string[] = [];
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ can: (p: string) => permissions.includes(p) }) }));
vi.mock('../context/PageContentContext', () => ({ usePageContent: () => ({ customPages: [{ slug: 'rota', title: 'Team rota' }] }) }));

const { CommandPalette } = await import('./CommandPalette');

/** The page names offered for a search */
function search(text: string): string[] {
  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  act(() => root.render(<MemoryRouter><CommandPalette onClose={() => {}} /></MemoryRouter>));
  const input = container.querySelector<HTMLInputElement>('.cmdk-input')!;
  act(() => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  const found = [...container.querySelectorAll('.cmdk-item div div div:first-child')].map((e) => e.textContent!);
  act(() => root.unmount());
  container.remove();
  return found;
}

describe('CommandPalette', () => {
  it('focuses the search box when it opens', () => {
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    act(() => root.render(<MemoryRouter><CommandPalette onClose={() => {}} /></MemoryRouter>));
    expect(document.activeElement).toBe(container.querySelector('.cmdk-input'));
    act(() => root.unmount());
    container.remove();
  });

  it('offers only the pages the role can have', () => {
    permissions = [];
    for (const hidden of ['Data quality', 'Mailing list', 'Calendar Preplanning', 'Reporting — Escalations']) {
      expect(search(hidden)).not.toContain(hidden);
    }
    permissions = ['mappings:write', 'dataquality:read', 'mailing:export', 'calendar:manage', 'escalations:read'];
    for (const shown of ['ServiceNow Mappings', 'Data quality', 'Mailing list', 'Calendar Preplanning', 'Reporting — Escalations']) {
      expect(search(shown)).toContain(shown);
    }
  });

  it('offers New actions only to roles that can create', () => {
    permissions = [];
    for (const action of ['New project', 'New document', 'New customer']) expect(search(action)).not.toContain(action);
    permissions = ['consultancy:write', 'documents:write', 'accounts:write'];
    for (const action of ['New project', 'New document', 'New customer']) expect(search(action)).toContain(action);
  });

  it('finds every other page, and custom pages', () => {
    permissions = [];
    for (const page of ['ServiceNow Mappings', 'Calendar', 'Problems', 'Product Releases', 'Help', 'Consultancy Tasks', 'Estate Health', 'Reporting — Report Designer', 'Team rota']) {
      expect(search(page)).toContain(page);
    }
  });

  it('asks which customer before logging an activity (issue #663)', () => {
    permissions = [];
    expect(search('Log activity')).not.toContain('Log activity');
    permissions = ['accounts:write'];
    accounts.push({ id: 'a1', name: 'Contoso' });
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    act(() => root.render(<MemoryRouter><CommandPalette onClose={() => {}} /></MemoryRouter>));
    const item = (name: string) => [...container.querySelectorAll<HTMLButtonElement>('.cmdk-item')].find((b) => b.textContent!.startsWith(name))!;
    act(() => item('Log activity').click());
    expect(container.querySelector<HTMLInputElement>('.cmdk-input')!.placeholder).toBe('Which customer?');
    act(() => item('Contoso').click());
    expect(container.textContent).toBe('log for a1');
    act(() => root.unmount());
    container.remove();
    accounts.length = 0;
  });
});
