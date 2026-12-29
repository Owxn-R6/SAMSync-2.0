import { act, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import type { AccountContact } from '../types';
import { localDate } from '../utils/localDate';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const soon = localDate(new Date(Date.now() + 10 * 86_400_000));
const data = {
  accounts: [
    { id: 'top', name: 'Group Co', parentAccountId: '' },
    { id: 'kid', name: 'Kid Co', parentAccountId: 'top' },
    { id: 'grand', name: 'Grand Co', parentAccountId: 'kid' },
    { id: 'alone', name: 'Alone Co', parentAccountId: '' },
  ],
  cases: [
    { id: 'c1', accountId: 'kid', isActive: true },
    { id: 'c2', accountId: 'grand', isActive: true },
    { id: 'c3', accountId: 'grand', isActive: false },
  ],
  renewals: [
    { id: 'r1', accountId: 'grand', endDate: soon, expired: false },
    { id: 'r2', accountId: 'kid', endDate: '2099-01-01', expired: false },
  ],
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));

const { AccountGroupCard } = await import('./AccountGroupCard');
const { ContactOrgTree } = await import('./ContactOrgTree');

const render = (node: ReactNode) => {
  const container = document.createElement('div');
  const root = createRoot(container);
  act(() => root.render(<MemoryRouter>{node}</MemoryRouter>));
  return { container, root };
};

// Issue #556
describe('AccountGroupCard', () => {
  it('rolls up the whole group on the parent and shows the path on a child', () => {
    const top = render(<AccountGroupCard accountId="top" />);
    expect(top.container.textContent).toContain('2 customers below this one, 2 open cases, 1 renewals due');
    // A child's row counts its own children too
    expect([...top.container.querySelectorAll('tbody tr')].map((r) => r.textContent)).toEqual(['Kid Co21']);
    act(() => top.root.unmount());

    const grand = render(<AccountGroupCard accountId="grand" />);
    expect(grand.container.querySelector('nav')?.textContent).toBe('Group Co › Kid Co › Grand Co');
    act(() => grand.root.unmount());
  });

  it('shows nothing for an account outside any group', () => {
    const alone = render(<AccountGroupCard accountId="alone" />);
    expect(alone.container.innerHTML).toBe('');
    act(() => alone.root.unmount());
  });
});

describe('ContactOrgTree', () => {
  const person = (id: string, reportsToContactId = '') => ({ id, accountId: 'a', fullName: id, reportsToContactId }) as AccountContact;

  it('nests reports under their manager and opens a contact', () => {
    const onEdit = vi.fn();
    const { container, root } = render(<ContactOrgTree contacts={[person('Boss'), person('Report', 'Boss')]} onEdit={onEdit} />);
    expect(container.querySelector('li li')?.textContent).toBe('Report');
    act(() => container.querySelector('button')!.click());
    expect(onEdit).toHaveBeenCalledWith(expect.objectContaining({ id: 'Boss' }));
    act(() => root.unmount());
  });

  it('stays hidden until someone reports to someone', () => {
    const { container, root } = render(<ContactOrgTree contacts={[person('Boss'), person('Gone', 'missing')]} onEdit={() => undefined} />);
    expect(container.innerHTML).toBe('');
    act(() => root.unmount());
  });
});
