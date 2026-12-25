import { describe, expect, it } from 'vitest';
import { AccountRenewal } from '../types';
import { daysUntil, decisionLabel, pounds, primaryRenewal } from './renewals';

const ren = (id: string, endDate: string, expired = false) => ({ id, endDate, expired }) as AccountRenewal;

describe('primaryRenewal', () => {
  it('picks the next renewal still to come, not an old expired one', () => {
    const rows = [ren('old', '2020-01-01', true), ren('later', '2027-06-01'), ren('next', '2027-01-15')];
    expect(primaryRenewal(rows, '2026-12-22')?.id).toBe('next');
  });

  it('falls back to the most recently ended renewal when all have passed', () => {
    const rows = [ren('older', '2020-01-01', true), ren('recent', '2025-03-01', true)];
    expect(primaryRenewal(rows, '2026-12-22')?.id).toBe('recent');
  });

  it('is undefined with no renewals', () => {
    expect(primaryRenewal([], '2026-12-22')).toBeUndefined();
  });
});

describe('daysUntil', () => {
  it('counts whole days, negative once passed', () => {
    expect(daysUntil('2026-12-31', '2026-12-22')).toBe(9);
    expect(daysUntil('2026-12-20', '2026-12-22')).toBe(-2);
    expect(daysUntil('—', '2026-12-22')).toBeNull();
    expect(daysUntil(undefined, '2026-12-22')).toBeNull();
  });
});

describe('decisionLabel (issue #549)', () => {
  const today = '2027-01-10';
  it('counts to the notice-based decide-by day when there is one, else to the end date', () => {
    expect(decisionLabel({ decideBy: '2027-03-31', endDate: '2027-06-30', expired: false }, today)).toBe('80 days to decide');
    expect(decisionLabel({ decideBy: '', endDate: '2027-01-11', expired: false }, today)).toBe('1 day to the end date');
  });
  it('says when the decision is overdue, and nothing once the renewal has ended', () => {
    expect(decisionLabel({ decideBy: '2027-01-01', endDate: '2027-03-31', expired: false }, today)).toBe('Decision 9 days overdue');
    expect(decisionLabel({ decideBy: '', endDate: '2027-01-01', expired: false }, today)).toBeNull();
    expect(decisionLabel({ decideBy: '', endDate: '2027-03-31', expired: true }, today)).toBeNull();
  });
});

describe('pounds', () => {
  it('shows whole pounds', () => expect(pounds(12345.67)).toBe('£12,346'));
});
