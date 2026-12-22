import { AccountRenewal } from '../types';

/**
 * The renewal a customer's report row is about: the next one still to come, or, when every renewal has passed,
 * the one that ended most recently. `today` is YYYY-MM-DD.
 */
export function primaryRenewal(renewals: AccountRenewal[], today: string): AccountRenewal | undefined {
  const byEnd = [...renewals].sort((a, b) => a.endDate.localeCompare(b.endDate));
  return byEnd.find((r) => !r.expired && r.endDate >= today) ?? byEnd[byEnd.length - 1];
}

/** Whole days from `today` to `endDate` (both YYYY-MM-DD); negative once it has passed. Null when there's no date. */
export function daysUntil(endDate: string | undefined, today: string): number | null {
  if (!endDate || !/^\d{4}-\d{2}-\d{2}/.test(endDate)) return null;
  return Math.round((Date.parse(endDate.slice(0, 10)) - Date.parse(today)) / 86_400_000);
}
