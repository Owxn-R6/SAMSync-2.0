import { describe, expect, it } from 'vitest';
import { accountManagerKey, suggestAccountManagers } from './accountManagers';

const NAMES = ['Jane Doe', 'John Smith', 'Johnny Cash', 'Sam Lee'];

describe('suggestAccountManagers', () => {
  it('finds names containing the text, whatever the case or spacing', () => {
    expect(suggestAccountManagers(NAMES, '  JOHN ')).toEqual(['John Smith', 'Johnny Cash']);
    expect(suggestAccountManagers(NAMES, 'lee')).toEqual(['Sam Lee']);
  });

  it('finds close matches, and puts an exact one first', () => {
    expect(suggestAccountManagers(NAMES, 'Jon Smth')).toEqual(['John Smith']);
    expect(suggestAccountManagers(NAMES, 'jane doe')[0]).toBe('Jane Doe');
  });

  it('suggests nothing for a new name, and everything (up to the limit) when empty', () => {
    expect(suggestAccountManagers(NAMES, 'Priya Patel')).toEqual([]);
    expect(suggestAccountManagers(NAMES, '', 2)).toEqual(['Jane Doe', 'John Smith']);
  });

  it('keys names the way db/099 does', () => {
    expect(accountManagerKey('  Jane \t  DOE ')).toBe('jane doe');
  });
});
