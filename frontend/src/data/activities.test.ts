import { describe, expect, it } from 'vitest';
import { AccountActivity } from '../types';
import { myDueFollowUps, noTouchSince } from './activities';

const now = new Date('2026-06-30T12:00:00Z');

const activity = (id: string, followUpDate: string | undefined, followUpOwner = 'Sam Example', followUpDone = false) =>
  ({ id, followUpDate, followUpOwner, followUpDone }) as AccountActivity;

describe('activities', () => {
  it('counts an account as untouched after N days, or when never touched', () => {
    expect(noTouchSince('2026-05-31', 30, now)).toBe(true);
    expect(noTouchSince('2026-06-01', 30, now)).toBe(false);
    expect(noTouchSince(undefined, 90, now)).toBe(true);
  });

  it('lists my overdue and next-7-days follow-ups, soonest first', () => {
    const due = myDueFollowUps(
      [
        activity('week', '2026-07-07'),
        activity('later', '2026-07-08'),
        activity('overdue', '2026-01-01', ' sam example '),
        activity('theirs', '2026-07-01', 'Someone Else'),
        activity('done', '2026-07-01', 'Sam Example', true),
        activity('none', undefined),
      ],
      'Sam Example',
      now
    );
    expect(due.map((a) => a.id)).toEqual(['overdue', 'week']);
  });
});
