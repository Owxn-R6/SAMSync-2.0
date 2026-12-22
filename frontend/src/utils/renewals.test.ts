import { describe, expect, it } from 'vitest';
import { AccountRenewal } from '../types';
import { daysUntil, primaryRenewal } from './renewals';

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
