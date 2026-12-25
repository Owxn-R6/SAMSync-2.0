import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { RenewalForecastSummary } from '../types';

/**
 * Issue #549: the renewals ending in the next 12 months weighted by ORBIT's band, from the API. Null until loaded, without
 * finance access (values are consultancy:finance data, and the API refuses others), or when the API can't be reached.
 * Loads again when the renewals change, so an edited value shows.
 */
export function useRenewalForecast(accountId?: string): RenewalForecastSummary | null {
  const { role, can } = useRole();
  const { renewals } = useSamSyncData();
  const allowed = can('consultancy:finance');
  const [forecast, setForecast] = useState<RenewalForecastSummary | null>(null);
  useEffect(() => {
    if (!allowed) return;
    let live = true;
    const query = accountId ? `?accountId=${encodeURIComponent(accountId)}` : '';
    fetchWithFallback<RenewalForecastSummary | null>(`/renewals/forecast${query}`, role, null)
      .then((res) => live && setForecast(res.data))
      .catch(() => live && setForecast(null)); // the rest of the page still works
    return () => {
      live = false;
    };
  }, [allowed, accountId, role, renewals]);
  return allowed ? forecast : null;
}
