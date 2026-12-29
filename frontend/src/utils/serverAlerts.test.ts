import { describe, expect, it } from 'vitest';
import { sortAlerts, type ServerAlert } from './serverHealth';

const alert = (issue: string, severity: 'Red' | 'Amber', at: string | null): ServerAlert => ({
  issue, severity, at, what: issue, where: '', atLabel: 'Seen at check-in',
});

describe('sortAlerts', () => {
  it('puts the worst first, then the newest, with untimed alerts last', () => {
    const sorted = sortAlerts([
      alert('amber-new', 'Amber', '2026-12-29T12:00:00Z'),
      alert('red-untimed', 'Red', null),
      alert('red-old', 'Red', '2026-12-28T12:00:00Z'),
      alert('red-new', 'Red', '2026-12-29T11:00:00Z'),
    ]);
    expect(sorted.map((a) => a.issue)).toEqual(['red-new', 'red-old', 'red-untimed', 'amber-new']);
  });
});
