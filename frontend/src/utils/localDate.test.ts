import { afterEach, describe, expect, it, vi } from 'vitest';
import { localDate } from './localDate';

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
