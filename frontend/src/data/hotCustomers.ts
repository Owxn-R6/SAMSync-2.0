import { Account, HotCustomerPeriod } from '../types';

const RAG_ORDER = { red: 0, amber: 1, green: 2 } as const;

/** RAG colour for a HOT level. No level, or an older one, counts as red (as hotLevelBadgeClass shows it). */
export const ragColour = (level?: string): 'red' | 'amber' | 'green' =>
  level === 'Green' ? 'green' : level === 'Amber' ? 'amber' : 'red';

/** Whole days from an ISO time to `now` (or to `end`), or null when the start is unknown. */
export function daysBetween(start: string | null | undefined, end: string | null | undefined, now = new Date()): number | null {
  const from = start ? Date.parse(start) : NaN;
  if (Number.isNaN(from)) return null;
  const to = end ? Date.parse(end) : now.getTime();
  return Math.max(0, Math.floor((to - from) / 86_400_000));
}

/** HOT customers, Red first, then Amber, then Green; within a colour, HOT longest first and unknown starts last. */
export function sortHotAccounts(accounts: Account[]): Account[] {
  return accounts
    .filter((a) => a.isHotCustomer && !a.isRetired)
    .sort((a, b) => {
      const byLevel = RAG_ORDER[ragColour(a.hotEscalationLevel)] - RAG_ORDER[ragColour(b.hotEscalationLevel)];
      if (byLevel !== 0) return byLevel;
      const aStart = a.hotSince ? Date.parse(a.hotSince) : Infinity;
      const bStart = b.hotSince ? Date.parse(b.hotSince) : Infinity;
      return aStart - bStart || a.name.localeCompare(b.name);
    });
}

/** How long a HOT spell lasted, for the history log. */
export function describeDuration(period: Pick<HotCustomerPeriod, 'startedAt' | 'endedAt'>, now = new Date()): string {
  const days = daysBetween(period.startedAt, period.endedAt, now);
  if (days === null) return period.endedAt ? 'Not recorded' : 'Ongoing';
  const length = `${days} day${days === 1 ? '' : 's'}`;
  return period.endedAt ? length : `Ongoing: ${length}`;
}

/** KEEP IN STEP with AccountFieldOptions.MaxHotTextLength in the API. */
export const MAX_HOT_TEXT_LENGTH = 1000;
