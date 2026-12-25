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

/** Pounds, without pence: £12,346. */
export function pounds(value: number): string {
  return value.toLocaleString('en-GB', { style: 'currency', currency: 'GBP', maximumFractionDigits: 0 });
}

/** "45 days to decide", from the decide-by day when the service's notice is known, else "45 days to the end date". Null once ended or with no date. */
export function decisionLabel(renewal: Pick<AccountRenewal, 'decideBy' | 'endDate' | 'expired'>, today: string): string | null {
  const days = daysUntil(renewal.decideBy || renewal.endDate, today);
  if (days === null || renewal.expired || renewal.endDate < today) return null;
  const what = renewal.decideBy ? 'to decide' : 'to the end date';
  return days < 0 ? `Decision ${-days} days overdue` : `${days} day${days === 1 ? '' : 's'} ${what}`;
}
