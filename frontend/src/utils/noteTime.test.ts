import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';
import { formatNoteTime } from './noteTime';

beforeAll(() => vi.stubEnv('TZ', 'Europe/London'));
afterAll(() => vi.unstubAllEnvs());

describe('formatNoteTime', () => {
  it('shows a server time in local time, across midnight and in winter', () => {
    expect(formatNoteTime('2026-06-30T23:30:00Z')).toBe('2026-07-01 00:30');
    expect(formatNoteTime('2026-12-22T09:05:00Z')).toBe('2026-12-22 09:05');
  });

  it('leaves older plain values as they are', () => {
    expect(formatNoteTime('2026-06-30 09:15')).toBe('2026-06-30 09:15');
    expect(formatNoteTime('2026-01-01')).toBe('2026-01-01');
  });
});
