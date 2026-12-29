import { afterEach, describe, expect, it, vi } from 'vitest';
import { formatDate, formatDateTime, localDate } from './localDate';

describe('localDate', () => {
  afterEach(() => vi.unstubAllEnvs());

  it('gives the UK date just after midnight in British Summer Time, not the UTC one', () => {
    vi.stubEnv('TZ', 'Europe/London');
    const justAfterMidnight = new Date('2026-06-30T23:30:00Z'); // 00:30 on 1 July in the UK

    expect(justAfterMidnight.toISOString().slice(0, 10)).toBe('2026-06-30');
    expect(localDate(justAfterMidnight)).toBe('2026-07-01');
  });

  it('pads single-digit months and days', () => {
    expect(localDate(new Date(2026, 0, 5))).toBe('2026-01-05');
  });
});

describe('formatDate and formatDateTime', () => {
  it('show a date-only value without shifting it', () => {
    expect(formatDate('2026-12-03')).toBe('3 Dec 2026');
    expect(formatDate('2026-06-01')).toBe('1 Jun 2026');
    expect(formatDateTime('2026-12-03')).toBe('3 Dec 2026');
  });
  it('use London time either side of GMT and BST', () => {
    expect(formatDateTime('2026-12-03T14:05:00Z')).toBe('3 Dec 2026, 14:05');
    expect(formatDateTime('2026-06-30T23:30:00Z')).toBe('1 Jul 2026, 00:30');
    expect(formatDate('2026-06-30T23:30:00+00:00')).toBe('1 Jul 2026');
    expect(formatDateTime('2026-03-29T00:59:00Z')).toBe('29 Mar 2026, 00:59');
    expect(formatDateTime('2026-03-29T01:00:00Z')).toBe('29 Mar 2026, 02:00');
    expect(formatDateTime('2026-10-25T01:00:00Z')).toBe('25 Oct 2026, 01:00');
  });
  it('leave a time with no zone as written', () => {
    expect(formatDateTime('2026-11-28 14:22')).toBe('28 Nov 2026, 14:22');
  });
  it('show a dash for nothing or not a date', () => {
    for (const v of [null, undefined, '', 'soon', '2026-13-45', '—']) expect(formatDate(v)).toBe('—');
  });
});
