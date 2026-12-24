import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AppUser } from '../types';
import { chooseOption, chosenValue } from './chooseOption';
import { PersonPicker } from './PersonPicker';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const user = (id: string, fullName: string, extra: Partial<AppUser> = {}): AppUser => ({
  id,
  fullName,
  email: `${id}@example.test`,
  role: 'Consultant',
  isActive: true,
  ...extra,
});
const USERS = [user('u2', 'Bo Rider'), user('u1', 'Ana Lyst'), user('u3', 'Cy Off', { isAssignable: false }), user('u4', 'Di Gone', { isActive: false })];

describe('PersonPicker (issue #486)', () => {
  let container: HTMLDivElement;
  let root: Root;
  const onChange = vi.fn();
  const labels = () => [...container.querySelectorAll('[role="option"]')].map((o) => o.textContent);
  const show = (userId: string | null, name: string | null) =>
    act(() => root.render(<PersonPicker aria-label="Owner" users={USERS} userId={userId} name={name} onChange={onChange} />));

  beforeEach(() => {
    onChange.mockReset();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('offers only active users who can be assigned to, by name, and gives back the id and name', () => {
    show(null, null);
    expect(labels()).toEqual(['Not set', 'Ana Lyst', 'Bo Rider']);
    act(() => chooseOption(container, 'u2'));
    expect(onChange).toHaveBeenCalledWith('u2', 'Bo Rider');
    show('u2', 'Bo Rider');
    act(() => chooseOption(container, ''));
    expect(onChange).toHaveBeenLastCalledWith('', '');
  });

  it('keeps someone already set who can no longer be assigned to, and an older name with no user', () => {
    show('u3', 'Cy Off');
    expect(labels()).toContain('Cy Off');
    expect(chosenValue(container)).toBe('u3');

    show(null, 'Old Name');
    expect(labels()).toContain('Old Name (not a Sync user)');
    expect(container.querySelector('input')!.value).toBe('Old Name (not a Sync user)');
    act(() => chooseOption(container, '__kept__'));
    expect(onChange).not.toHaveBeenCalled();
  });
});
