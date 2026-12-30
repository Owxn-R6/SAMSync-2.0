import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption } from '../components/chooseOption';
import { forgetListState } from '../hooks/useListState';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const account = (id: string, name: string, samSupportOwner: string) => ({ id, name, samSupportOwner, isHotCustomer: true });
const showToast = vi.hoisted(() => vi.fn());
const data = {
  updateAccount: vi.fn(async () => {}),
  accounts: [account('a1', 'Contoso', 'Kim Test'), account('a2', 'Fabrikam', 'Alex Test')],
  cases: [],
  notes: [],
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
vi.mock('../api/client', () => ({ fetchWithFallback: async () => ({ data: [] }) }));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Kim Test', isAuthenticatedMode: false }),
}));

const { HotCustomersPage } = await import('./HotCustomersPage');

describe('HotCustomersPage list state', () => {
  let container: HTMLDivElement;
  let root: Root;
  const open = () => {
    container = document.createElement('div');
    root = createRoot(container);
    act(() => root.render(<MemoryRouter><HotCustomersPage /></MemoryRouter>));
  };
  const names = () => [...container.querySelectorAll('a.table-link')].map((a) => a.textContent);
  const mine = () => container.querySelector<HTMLInputElement>('#my-hot-accounts')!;

  beforeEach(() => {
    forgetListState();
    window.localStorage.clear();
  });
  afterEach(() => act(() => root.unmount()));

  it('narrows to my accounts and remembers it', () => {
    open();
    act(() => mine().click());
    expect(names()).toEqual(['Contoso']);
    act(() => root.unmount());
    open();
    expect(mine().checked).toBe(true);
    expect(names()).toEqual(['Contoso']);
  });

  it('says so when an inline HOT change is saved', async () => {
    open();
    await act(async () => chooseOption(container.querySelector('[aria-label="HOT level for Contoso"]')!, 'Red'));
    expect(showToast).toHaveBeenCalledWith('Saved HOT level for Contoso');
  });

  it('restores a saved view, and Clear filters brings the rest back after no match', () => {
    window.localStorage.setItem('samsync_saved_views:local:hot-customers', JSON.stringify([
      { name: 'Fab', state: { search: 'fab', mineOnly: false } },
      { name: 'Nothing', state: { search: 'zzz', mineOnly: false } },
    ]));
    open();
    const views = () => container.querySelector('input[aria-label="Saved views"]')!;
    act(() => chooseOption(views(), 'Fab'));
    expect(names()).toEqual(['Fabrikam']);
    act(() => chooseOption(views(), 'Nothing'));
    expect(container.textContent).toContain('No HOT customers match');
    act(() => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters')!.click());
    expect(names()).toHaveLength(2);
  });
});
