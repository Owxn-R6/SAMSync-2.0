import { describe, expect, it } from 'vitest';
import type { Account, AccountContact } from '../types';
import { accountAncestors, accountDescendants, orgTree, parentChoices, reportsToChoices } from './accountHierarchy';

const acc = (id: string, parentAccountId = '') => ({ id, name: id.toUpperCase(), parentAccountId }) as Account;
const person = (id: string, reportsToContactId = '', accountId = 'a') => ({ id, accountId, fullName: id, reportsToContactId }) as AccountContact;

// Issue #556
describe('account hierarchy', () => {
  // a > b > c > d; e has child f; g alone
  const accounts = [acc('a'), acc('b', 'a'), acc('c', 'b'), acc('d', 'c'), acc('e'), acc('f', 'e'), acc('g')];

  it('walks up and down the group', () => {
    expect(accountAncestors(accounts, 'd').map((a) => a.id)).toEqual(['a', 'b', 'c']);
    expect(accountDescendants(accounts, 'a').map((a) => a.id)).toEqual(['b', 'c', 'd']);
    expect(accountAncestors(accounts, 'g')).toEqual([]);
  });

  it('offers only parents without a loop and within five levels, as the API checks', () => {
    // b can't take itself or anything below it; e (with child f) can sit under c (3 + 2 = 5) but not d (4 + 2 = 6)
    expect(parentChoices(accounts, 'b').map((a) => a.id)).toEqual(['a', 'e', 'f', 'g']);
    expect(parentChoices(accounts, 'e').map((a) => a.id)).toEqual(['a', 'b', 'c', 'g']);
    expect(parentChoices(accounts, 'g').map((a) => a.id)).toContain('d');
  });

  it('stops at a loop already stored', () => {
    const looped = [acc('x', 'y'), acc('y', 'x')];
    expect(accountAncestors(looped, 'x').map((a) => a.id)).toEqual(['y']);
    expect(accountDescendants(looped, 'x').map((a) => a.id)).toEqual(['y']);
  });

  it('offers contacts on the same account who do not already report to them', () => {
    const contacts = [person('boss'), person('mid', 'boss'), person('junior', 'mid'), person('other', '', 'b')];
    expect(reportsToChoices(contacts, contacts[0]).map((c) => c.id)).toEqual([]);
    expect(reportsToChoices(contacts, contacts[2]).map((c) => c.id)).toEqual(['boss', 'mid']);
  });

  it('builds the org chart with a removed manager at the top', () => {
    const tree = orgTree([person('boss'), person('mid', 'boss'), person('junior', 'mid'), person('orphan', 'gone')]);
    expect(tree.map((n) => n.contact.id)).toEqual(['boss', 'orphan']);
    expect(tree[0].reports[0].reports[0].contact.id).toBe('junior');
  });
});
