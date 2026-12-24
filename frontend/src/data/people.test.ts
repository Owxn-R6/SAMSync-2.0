import { describe, expect, it } from 'vitest';
import type { AppUser } from '../types';
import { KEEP_OLD_NAME, personOptions } from './people';

const u = (id: string, fullName: string, over: Partial<AppUser> = {}) => ({ id, fullName, email: '', role: 'Consultant', isActive: true, ...over }) as AppUser;
const users = [u('b', 'Bob Day'), u('a', 'Ann Lee'), u('c', 'Cat Fox', { canBeAssigned: false }), u('d', 'Dan Gone', { isActive: false })];

describe('personOptions (issue #486)', () => {
  it('offers active users who can be assigned, by name', () => {
    expect(personOptions(users)).toEqual([{ value: 'a', label: 'Ann Lee' }, { value: 'b', label: 'Bob Day' }]);
  });

  it('still shows who the record has when they cannot be picked', () => {
    expect(personOptions(users, 'c').slice(-1)[0]).toEqual({ value: 'c', label: "Cat Fox (can't be assigned)" });
    expect(personOptions(users, 'd').slice(-1)[0]).toEqual({ value: 'd', label: 'Dan Gone (has left)' });
    expect(personOptions(users, 'zz', 'Old Person').slice(-1)[0]).toEqual({ value: 'zz', label: 'Old Person (no longer in Sync)' });
    expect(personOptions(users, '', 'Typed Name').slice(-1)[0]).toEqual({ value: KEEP_OLD_NAME, label: 'Typed Name (not a Sync user)' });
    expect(personOptions(users, 'a', 'Ann Lee')).toHaveLength(2);
  });
});
