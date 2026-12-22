import { AccountActivity } from '../types';
import { localDate } from '../utils/localDate';

/** KEEP IN STEP with AccountItemValidation.ActivityTypes and the check in db/039. */
export const ACTIVITY_TYPES = ['Call', 'Meeting', 'Email', 'QBR', 'Workshop', 'Site visit', 'Other'] as const;

export const NO_TOUCH_DAYS = [30, 60, 90] as const;

/** How far ahead Home looks for follow-ups. */
export const FOLLOW_UP_WINDOW_DAYS = 7;

export function isoDay(now: Date, offsetDays = 0): string {
  return localDate(new Date(now.getTime() + offsetDays * 86_400_000));
}

/** True when the last activity is at least `days` old, or there has never been one. */
export function noTouchSince(lastTouch: string | undefined, days: number, now = new Date()): boolean {
  return !lastTouch || lastTouch <= isoDay(now, -days);
}

/** The person's open follow-ups that are overdue or due within the window, soonest first. */
export function myDueFollowUps(activities: AccountActivity[], userName: string, now = new Date()): AccountActivity[] {
  const me = userName.trim().toLowerCase();
  const until = isoDay(now, FOLLOW_UP_WINDOW_DAYS);
  return activities
    .filter((a) => !a.followUpDone && !!a.followUpDate && a.followUpDate <= until && a.followUpOwner?.trim().toLowerCase() === me)
    .sort((a, b) => a.followUpDate!.localeCompare(b.followUpDate!));
}
