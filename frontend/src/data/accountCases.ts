import { SupportCase } from '../types';

const stateOrder: Record<SupportCase['state'], number> = {
  Open: 0,
  'Awaiting Customer': 1,
  Resolved: 2,
  Closed: 3,
};

/** One customer's cases for the account page: open ones first, then newest opened first. */
export function casesForAccount(cases: SupportCase[], accountId: string): SupportCase[] {
  return cases
    .filter((c) => c.accountId === accountId)
    .sort((a, b) => {
      const byState = (stateOrder[a.state] ?? 9) - (stateOrder[b.state] ?? 9);
      if (byState !== 0) return byState;
      return (Date.parse(b.openedAt) || 0) - (Date.parse(a.openedAt) || 0);
    });
}
