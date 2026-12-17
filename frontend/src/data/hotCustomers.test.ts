import { describe, expect, it } from 'vitest';
import { Account } from '../types';
import { daysBetween, describeDuration, ragColour, sortHotAccounts } from './hotCustomers';

const acc = (id: string, level: string | undefined, hotSince?: string, isHotCustomer = true) =>
  ({ id, name: id, isHotCustomer, hotEscalationLevel: level, hotSince }) as Account;

const now = new Date('2026-12-17T12:00:00Z');

describe('hot customers', () => {
  it('lists Red, then Amber, then Green; longest HOT first; unknown starts last; not-HOT left out', () => {
    const sorted = sortHotAccounts([
      acc('green', 'Green', '2026-01-01T00:00:00Z'),
      acc('amber-new', 'Amber', '2026-12-10T00:00:00Z'),
      acc('red-unknown', 'Red'),
      acc('amber-old', 'Amber', '2026-11-01T00:00:00Z'),
      acc('red', 'Red', '2026-12-01T00:00:00Z'),
      acc('old-level', 'Priority Escalation (Level 1)', '2026-06-01T00:00:00Z'),
      acc('cold', 'Red', '2026-01-01T00:00:00Z', false),
    ]);
    expect(sorted.map((a) => a.id)).toEqual(['old-level', 'red', 'red-unknown', 'amber-old', 'amber-new', 'green']);
  });

  it('colours an unknown level red', () => {
    expect([ragColour('Green'), ragColour('Amber'), ragColour('Red'), ragColour(undefined)]).toEqual(['green', 'amber', 'red', 'red']);
  });

  it('counts whole days, to now while ongoing', () => {
    expect(daysBetween('2026-12-07T12:00:00Z', null, now)).toBe(10);
    expect(daysBetween('2026-12-01T00:00:00Z', '2026-12-03T23:00:00Z', now)).toBe(2);
    expect(daysBetween(null, null, now)).toBeNull();
  });

  it('describes an ongoing spell, a closed one and one with no recorded start', () => {
    expect(describeDuration({ startedAt: '2026-12-07T12:00:00Z', endedAt: null }, now)).toBe('Ongoing: 10 days');
    expect(describeDuration({ startedAt: '2026-12-01T00:00:00Z', endedAt: '2026-12-02T00:00:00Z' }, now)).toBe('1 day');
    expect(describeDuration({ startedAt: null, endedAt: null }, now)).toBe('Ongoing');
    expect(describeDuration({ startedAt: null, endedAt: '2026-12-02T00:00:00Z' }, now)).toBe('Not recorded');
  });
});
