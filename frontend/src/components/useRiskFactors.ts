import { useCallback, useEffect, useState } from 'react';
import { apiJson, fetchWithFallback } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import type { AccountTab } from '../pages/account/accountTables';

export interface RiskFactor {
  key: string;
  label: string;
  facts: string;
  tab: AccountTab;
  cases?: { id: string; caseNumber: string; accountName: string; shortDescription: string }[] | null;
}

/** The account's factors (the same for each of its renewals) and how to mark one as known. */
export function useRiskFactors(accountId: string, changed: unknown) {
  const { role } = useRole();
  const [factors, setFactors] = useState<RiskFactor[]>([]);
  const reconnects = useReconnectCount();
  const load = useCallback(
    () =>
      fetchWithFallback<RiskFactor[] | null>(`/renewals/risk?accountId=${encodeURIComponent(accountId)}`, role, null)
        // Anything that isn't a list (an old API, a stand-in) shows nothing rather than breaking the page
        .then((res) => setFactors(Array.isArray(res.data) ? res.data : []))
        .catch(() => setFactors([])),
    [accountId, role]
  );
  useEffect(() => {
    void load();
  }, [load, reconnects, changed]);
  const markKnown = async (factor: string, reason: string) => {
    await apiJson(`/renewals/risk/known`, role, { method: 'POST', body: { accountId, factor, reason } });
    await load();
  };
  return { factors, markKnown };
}
