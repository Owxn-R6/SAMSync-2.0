import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { forgetListState } from '../hooks/useListState';
import { chooseOption } from '../components/chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const supportCase = (id: string, isActive: boolean) => ({
  id,
  caseNumber: id,
  accountName: 'Contoso',
  shortDescription: `Case ${id}`,
  contactName: '',
  assignedUser: 'Sam',
  state: isActive ? 'Open' : 'Closed',
  priority: 'P2',
  isActive,
  openedAt: '2026-12-01T00:00:00Z',
});
const data = {
  users: [],
  updateCase: vi.fn(async () => {}),
  loadClosedCases: vi.fn(async () => {}),
  allCasesLoaded: false,
  cases: [
    { ...supportCase('CS-OPEN', true), caseSource: 'ServiceNow', accountId: 'a1' },
    supportCase('CS-CLOSED', false),
    // A ServiceNow case whose customer isn't mapped yet
    { ...supportCase('CS-UNMAPPED', true), caseSource: 'ServiceNow', accountId: '', accountName: '' },
    { ...supportCase('CS-VENDOR', true), caseSource: 'Flexera', accountId: 'a1', isVendorCase: true },
  ],
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
const who = { bulk: false };
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ user: { id: 'u1' }, role: 'Admin', can: (p: string) => (p === 'cases:write' && writer) || (p === 'bulk:data' && who.bulk) }),
}));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

let writer = false;
const { CasesPage } = await import('./CasesPage');

describe('CasesPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  const render = () =>
    act(() =>
      root.render(
        <MemoryRouter>
          <CasesPage />
        </MemoryRouter>
      )
    );

  beforeEach(() => {
    // The page remembers its filters between visits, so each test starts from a fresh list
    forgetListState();
    data.loadClosedCases.mockClear();
    window.localStorage.clear();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    render();
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  // The main table is the first; the Not mapped section has its own
  const shown = () => [...container.querySelector('.data-table')!.querySelectorAll('tbody a')].map((a) => a.textContent);
  const notMapped = () => [...container.querySelectorAll('.not-mapped-cases tbody a')].map((a) => a.textContent);

  it('edits state in place, except where ServiceNow or Flexera owns it', async () => {
    writer = true;
    act(() => (container.querySelector('#show-closed-cases') as HTMLInputElement).click());
    act(() => (container.querySelector('#show-vendor-cases') as HTMLInputElement).click());
    writer = false;
    const state = (id: string) => container.querySelector(`input[aria-label="State of ${id}"]`);
    const assignee = (id: string) => container.querySelector(`input[aria-label="Assigned to for ${id}"]`);
    expect(state('CS-OPEN')).toBeNull();
    expect(assignee('CS-OPEN')).toBeNull();
    expect(state('CS-VENDOR')).toBeNull();
    expect(assignee('CS-VENDOR')).not.toBeNull();
    await act(async () => chooseOption(state('CS-CLOSED')!, 'Resolved'));
    expect(data.updateCase).toHaveBeenCalledWith(expect.objectContaining({ id: 'CS-CLOSED', state: 'Resolved', isActive: false }));
  });

  it('hides closed cases until Show closed cases is ticked', () => {
    expect(shown()).toEqual(['CS-OPEN']);
    act(() => (container.querySelector('#show-closed-cases') as HTMLInputElement).click());
    expect(shown()).toEqual(expect.arrayContaining(['CS-OPEN', 'CS-CLOSED']));
  });

  it('fetches the older closed cases only once Show closed cases is ticked', () => {
    expect(data.loadClosedCases).not.toHaveBeenCalled();
    act(() => (container.querySelector('#show-closed-cases') as HTMLInputElement).click());
    expect(data.loadClosedCases).toHaveBeenCalledTimes(1);
  });

  it('files ServiceNow cases with no mapped customer under Not mapped', () => {
    expect(shown()).not.toContain('CS-UNMAPPED');
    expect(notMapped()).toEqual(['CS-UNMAPPED']);
    expect(container.querySelector('.not-mapped-cases summary')?.textContent).toContain('Not mapped (1)');
  });

  it('sums hidden closed cases into one row that shows them when clicked', () => {
    const row = container.querySelector('.data-table .closed-cases-row button') as HTMLButtonElement;
    expect(row.textContent).toBe('1 recently closed case: click to show all closed');
    act(() => row.click());
    expect(shown()).toEqual(expect.arrayContaining(['CS-OPEN', 'CS-CLOSED']));
    expect(container.querySelector('.data-table .closed-cases-row')).toBeNull();
  });

  it('hides vendor cases by default, says how many, and shows them when ticked (#419)', () => {
    expect(shown()).not.toContain('CS-VENDOR');
    const hidden = [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('vendor case hidden'));
    expect(hidden?.textContent).toBe('1 vendor case hidden: show');
    act(() => (container.querySelector('#show-vendor-cases') as HTMLInputElement).click());
    expect(shown()).toEqual(expect.arrayContaining(['CS-OPEN', 'CS-VENDOR']));
    expect(container.textContent).not.toContain('vendor case hidden');
  });

  it('remembers Show vendor cases per user', () => {
    act(() => (container.querySelector('#show-vendor-cases') as HTMLInputElement).click());
    expect(window.localStorage.getItem('samsync_show_vendor_cases:u1')).toBe('1');
    act(() => root.unmount());
    root = createRoot(container);
    render();
    expect((container.querySelector('#show-vendor-cases') as HTMLInputElement).checked).toBe(true);
    expect(shown()).toContain('CS-VENDOR');
  });

  it('resets Show vendor cases and the column filters on Clear filters', () => {
    act(() => (container.querySelector('#show-vendor-cases') as HTMLInputElement).click());
    act(() => [...container.querySelectorAll('button')].find((b) => b.textContent?.trim().startsWith('Filters'))!.click());
    const column = container.querySelector<HTMLInputElement>('.data-table thead input')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(column, 'nothing matches');
      column.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(shown()).toEqual([]);
    const clear = [...container.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters')!;
    act(() => clear.click());
    expect((container.querySelector('#show-vendor-cases') as HTMLInputElement).checked).toBe(false);
    expect(shown()).toEqual(['CS-OPEN']);
  });

  it('locks State and Assigned to in bulk edit while a ServiceNow case is ticked (#693)', () => {
    who.bulk = true;
    render();
    act(() => (container.querySelector('input[aria-label="Select CS-OPEN"]') as HTMLInputElement).click());
    const field = (label: string) => container.querySelector(`.bulk-bar input[aria-label="${label}"]`) as HTMLInputElement;
    expect(field('State').disabled).toBe(true);
    expect(field('State').value).toContain('Managed in ServiceNow');
    expect(field('Assigned to').disabled).toBe(true);
    expect(field('Priority').disabled).toBe(false);
    who.bulk = false;
  });
});
