import { localDate } from './localDate';
import type { SupportCase } from '../types';

// Issue #677: the cases behind a Case analytics figure. KEEP IN STEP with CaseAnalytics.cs, which counts them.

export interface AnalyticsFilters {
  accountId: string;
  owner: string;
  source: string;
  category: string;
}

export interface AnalyticsCase {
  c: SupportCase;
  /** yyyy-MM-dd, '' when not closed. */
  opened: string;
  closed: string;
  /** Days open today, and its ageing band: 0: 0–7, 1: 8–30, 2: 31–90, 3: over 90. */
  days: number;
  band: number;
}

const same = (a: string | null | undefined, b: string) => (a ?? '').trim().toLowerCase() === b.trim().toLowerCase();
const date = (v?: string) => (/^\d{4}-\d{2}-\d{2}/.test(v ?? '') ? v!.slice(0, 10) : '');

export const caseOwner = (c: SupportCase) => c.assignedUser?.trim() || 'Unassigned';
export const caseCategoryName = (c: SupportCase) => c.category ?? 'Uncategorised';

export function analyticsCases(cases: SupportCase[], f: AnalyticsFilters, pick: (x: AnalyticsCase) => boolean, today = localDate()): AnalyticsCase[] {
  const matches = (value: string | null | undefined, filter: string) => !filter.trim() || same(value, filter);
  return cases.flatMap((c) => {
    const opened = date(c.openedAt);
    if (!opened || !matches(c.accountId, f.accountId) || !matches(c.assignedUser, f.owner) || !matches(c.caseSource, f.source) || !matches(caseCategoryName(c), f.category)) return [];
    const days = Math.round((Date.parse(today) - Date.parse(opened)) / 86_400_000);
    const x = { c, opened, closed: date(c.closedAt), days, band: days <= 7 ? 0 : days <= 30 ? 1 : days <= 90 ? 2 : 3 };
    return pick(x) ? [x] : [];
  });
}
