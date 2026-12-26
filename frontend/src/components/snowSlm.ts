import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { RoleName, SnowSlmSummary } from '../types';

const UNAVAILABLE: SnowSlmSummary = { status: 'unavailable', connection: null, reading: null };

/** Loads the account's latest Snow License Manager (SLM / SPE) reading. Null while loading. */
export function useSnowSlm(accountId: string | undefined, role: RoleName): SnowSlmSummary | null {
  const [loaded, setLoaded] = useState<{ key: string; data: SnowSlmSummary } | null>(null);
  const key = accountId ? `${accountId}|${role}` : '';
  useEffect(() => {
    if (!accountId) return;
    let cancelled = false;
    const done = (data: SnowSlmSummary) => {
      if (!cancelled) setLoaded({ key: `${accountId}|${role}`, data });
    };
    fetchWithFallback<SnowSlmSummary>(`/accounts/${encodeURIComponent(accountId)}/snow-slm`, role, UNAVAILABLE)
      .then((r) => done(r.data && typeof r.data.status === 'string' ? r.data : UNAVAILABLE))
      .catch(() => done(UNAVAILABLE));
    return () => {
      cancelled = true;
    };
  }, [accountId, role]);
  return loaded && loaded.key === key ? loaded.data : null;
}
