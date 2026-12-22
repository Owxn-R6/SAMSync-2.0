import type { SupportCase } from '../types';

/** Open cases per account id: active, not vendor cases (those are counted under our own case). */
export const openCaseCounts = (cases: SupportCase[]): Map<string, number> => {
  const counts = new Map<string, number>();
  for (const c of cases) if (c.isActive && !c.isVendorCase && c.accountId) counts.set(c.accountId, (counts.get(c.accountId) ?? 0) + 1);
  return counts;
};
