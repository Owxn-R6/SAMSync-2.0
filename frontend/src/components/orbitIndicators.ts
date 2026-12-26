import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { OrbitIndicators, RoleName } from '../types';

// Loading ORBIT's technical health and engagement for one account (OrbitIndicatorsCard shows them)

const UNAVAILABLE: OrbitIndicators = { status: 'unavailable', technicalHealth: null, engagement: null, customerJourneyStage: null };

/** Loads ORBIT's indicators for an account. Null while loading. */
export function useOrbitIndicators(accountId: string | undefined, role: RoleName): OrbitIndicators | null {
  // Kept with the account it belongs to, so moving to another account shows "Reading ORBIT" rather than the last one's scores
  const [loaded, setLoaded] = useState<{ key: string; data: OrbitIndicators } | null>(null);
  const key = accountId ? `${accountId}|${role}` : '';
  useEffect(() => {
    if (!accountId) return;
    let cancelled = false;
    const done = (data: OrbitIndicators) => {
      if (!cancelled) setLoaded({ key: `${accountId}|${role}`, data });
    };
    fetchWithFallback<OrbitIndicators>(`/accounts/${encodeURIComponent(accountId)}/orbit`, role, UNAVAILABLE)
      .then((r) => done(r.data && typeof r.data.status === 'string' ? r.data : UNAVAILABLE))
      .catch(() => done(UNAVAILABLE));
    return () => {
      cancelled = true;
    };
  }, [accountId, role]);
  return loaded && loaded.key === key ? loaded.data : null;
}

/** "15 Dec 2026" for ORBIT's ISO times, or null when it isn't a date. */
export function orbitDate(value: string | null): string | null {
  if (!value) return null;
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return null;
  return d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
}
