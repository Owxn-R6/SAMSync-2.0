import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AccountContact } from '../types';
import { AccountContactsCard } from './AccountContactsCard';
import { useTableControls } from './useTableControls';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const contacts = Array.from({ length: 8 }, (_, i) => ({
  id: `c${i + 1}`,
  fullName: `Person ${i + 1}`,
  email: `p${i + 1}@example.com`,
  applicationUsername: `user${i + 1}`,
  applicationRole: i === 6 ? 'Approver' : '',
  accountPermission: 'Viewer',
  contactRole: '',
})) as AccountContact[];
const columns = [{ key: 'name', label: 'Name', value: (c: AccountContact) => c.fullName }];

const onEdit = vi.fn();
const onAdd = vi.fn();
function Harness() {
  const table = useTableControls(contacts, columns);
  return <AccountContactsCard table={table} canWrite onAdd={onAdd} onEdit={onEdit} />;
}

describe('AccountContactsCard', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    vi.clearAllMocks();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => root.render(<Harness />));
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const names = () => [...container.querySelectorAll('tbody tr button')].map((b) => b.textContent);
  const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent?.includes(text))!;
  const search = (value: string) => {
    const input = container.querySelector('input[type="search"]') as HTMLInputElement;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  it('shows the first five until Show all, then Show fewer', () => {
    expect(names()).toEqual(['Person 1', 'Person 2', 'Person 3', 'Person 4', 'Person 5']);
    act(() => button('Show all (8)').click());
    expect(names()).toHaveLength(8);
    act(() => button('Show fewer').click());
    expect(names()).toHaveLength(5);
  });

  it('follows the current sort order', () => {
    act(() => button('Name').click());
    act(() => button('Name').click());
    expect(names()[0]).toBe('Person 8');
    expect(names()).toHaveLength(5);
  });

  it('searches every contact by name, email, username and role', () => {
    for (const value of ['person 7', 'P7@EXAMPLE', 'user7', 'approver']) {
      search(value);
      expect(names()).toEqual(['Person 7']);
    }
    search('nobody');
    expect(container.querySelector('[role="status"]')?.textContent).toBe('No contacts match your search.');
  });

  it('lists Main then Backup first until a column is sorted', () => {
    contacts[6].contactRole = 'Main';
    contacts[7].contactRole = 'Backup';
    act(() => root.render(<Harness key="roles" />));
    expect(names().slice(0, 3)).toEqual(['Person 7', 'Person 8', 'Person 1']);
    act(() => button('Name').click());
    expect(names()[0]).toBe('Person 1');
    contacts[6].contactRole = contacts[7].contactRole = '';
  });

  it('badges the stakeholder role and influence', () => {
    Object.assign(contacts[0], { stakeholderRole: 'Champion', influence: 'High' });
    act(() => root.render(<Harness key="stakeholder" />));
    const badges = [...container.querySelectorAll('tbody tr:first-child .badge')].map((b) => b.textContent);
    expect(badges).toEqual(expect.arrayContaining(['Champion', 'High influence']));
    Object.assign(contacts[0], { stakeholderRole: '', influence: '' });
  });

  it('keeps add and edit working', () => {
    act(() => button('Add').click());
    expect(onAdd).toHaveBeenCalled();
    act(() => button('Person 2').click());
    expect(onEdit).toHaveBeenCalledWith(contacts[1]);
  });
});
