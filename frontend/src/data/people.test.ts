import { describe, expect, it } from 'vitest';
import type { AppUser } from '../types';
import { KEEP_OLD_NAME, personOptions } from './people';

const u = (id: string, fullName: string, over: Partial<AppUser> = {}) => ({ id, fullName, email: '', role: 'Consultant', isActive: true, ...over }) as AppUser;
const users = [u('b', 'Bob Day'), u('a', 'Ann Lee'), u('c', 'Cat Fox', { canBeAssigned: false }), u('d', 'Dan Gone', { isActive: false })];

describe('personOptions (issue #486)', () => {
  it('offers active users who can be assigned, by name', () => {
    expect(personOptions(users, 'tasks')).toEqual([{ value: 'a', label: 'Ann Lee' }, { value: 'b', label: 'Bob Day' }]);
  });

  it('still shows who the record has when they cannot be picked', () => {
    expect(personOptions(users, 'tasks', 'c').slice(-1)[0]).toEqual({ value: 'c', label: "Cat Fox (can't be assigned)" });
    expect(personOptions(users, 'tasks', 'd').slice(-1)[0]).toEqual({ value: 'd', label: 'Dan Gone (has left)' });
    expect(personOptions(users, 'tasks', 'zz', 'Old Person').slice(-1)[0]).toEqual({ value: 'zz', label: 'Old Person (no longer in Sync)' });
    expect(personOptions(users, 'tasks', '', 'Typed Name').slice(-1)[0]).toEqual({ value: KEEP_OLD_NAME, label: 'Typed Name (not a Sync user)' });
    expect(personOptions(users, 'tasks', 'a', 'Ann Lee')).toHaveLength(2);
  });
});

it('offers a kind of work only to teams that do it, and still shows who the record has', () => {
  const moved: AppUser[] = [{ id: 'a', fullName: 'Ann Lee', email: 'a@example.test', role: 'Consultant', isActive: true, workKinds: ['renewals'] }];
  expect(personOptions(moved, 'projects')).toEqual([]);
  expect(personOptions(moved, 'renewals')).toHaveLength(1);
  expect(personOptions(moved, 'projects', 'a')).toEqual([{ value: 'a', label: "Ann Lee (can't be assigned)" }]);
});

describe('project tasks', () => {
  it('offers only the teams that do them, and anybody whose teams are not known', () => {
    const who: AppUser[] = [
      { id: 'a', fullName: 'Ann Lee', email: 'a@example.test', role: 'Consultant', isActive: true, workKinds: ['tasks', 'projectTasks'] },
      { id: 'b', fullName: 'Bob Day', email: 'b@example.test', role: 'Consultant', isActive: true, workKinds: ['tasks'] },
      { id: 'c', fullName: 'Cat Fox', email: 'c@example.test', role: 'Consultant', isActive: true },
    ];
    expect(personOptions(who, 'projectTasks').map((o) => o.value)).toEqual(['a', 'c']);
  });
});
