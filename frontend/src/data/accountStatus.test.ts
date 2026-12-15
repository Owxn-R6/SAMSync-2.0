import { describe, expect, it } from 'vitest';
import { Account } from '../types';
import { matchesStatus, retiredSummary } from './accountStatus';

const base = { id: 'a', name: 'Contoso' } as Account;
const retired: Account = {
  ...base,
  isRetired: true,
  retiredAt: '2026-12-15T22:40:00Z',
  retiredBy: 'Samira Patel',
  retiredReason: 'Moved supplier',
};

describe('matchesStatus', () => {
  it('hides retired accounts from the Active view and shows only them in Retired', () => {
    expect(matchesStatus(base, 'active')).toBe(true);
    expect(matchesStatus(retired, 'active')).toBe(false);
    expect(matchesStatus(base, 'retired')).toBe(false);
    expect(matchesStatus(retired, 'retired')).toBe(true);
    expect(matchesStatus(base, 'all')).toBe(true);
    expect(matchesStatus(retired, 'all')).toBe(true);
  });
});

describe('retiredSummary', () => {
  it('says when and by whom', () => {
    expect(retiredSummary(retired)).toBe('Retired 15 Dec 2026 by Samira Patel');
  });

  it('copes with a missing person or date, and says nothing for an active account', () => {
    expect(retiredSummary({ ...retired, retiredBy: null })).toBe('Retired 15 Dec 2026');
    expect(retiredSummary({ ...retired, retiredAt: 'not a date', retiredBy: null })).toBe('Retired');
    expect(retiredSummary(base)).toBe('');
  });
});
