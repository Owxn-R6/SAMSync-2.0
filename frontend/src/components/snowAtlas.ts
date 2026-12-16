import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { RoleName, SnowAtlasSummary } from '../types';

// Loading the account's latest Snow Atlas reading (SnowAtlasCard shows it)

const UNAVAILABLE: SnowAtlasSummary = { status: 'unavailable', connection: null, reading: null };

/** Loads the account's Snow Atlas reading. Null while loading. */
export function useSnowAtlas(accountId: string | undefined, role: RoleName): SnowAtlasSummary | null {
  // Kept with the account it belongs to, so moving to another account never shows the last one's figures
  const [loaded, setLoaded] = useState<{ key: string; data: SnowAtlasSummary } | null>(null);
  const key = accountId ? `${accountId}|${role}` : '';
  useEffect(() => {
    if (!accountId) return;
    let cancelled = false;
    const done = (data: SnowAtlasSummary) => {
      if (!cancelled) setLoaded({ key: `${accountId}|${role}`, data });
    };
    fetchWithFallback<SnowAtlasSummary>(`/accounts/${encodeURIComponent(accountId)}/snow-atlas`, role, UNAVAILABLE)
      .then((r) => done(r.data && typeof r.data.status === 'string' ? r.data : UNAVAILABLE))
      .catch(() => done(UNAVAILABLE));
    return () => {
      cancelled = true;
    };
  }, [accountId, role]);
  return loaded && loaded.key === key ? loaded.data : null;
}

/** "16 Dec 2026, 07:00" (UTC) for Snow Atlas times, or null when it isn't a date. */
export function atlasTime(value: string | null): string | null {
  if (!value) return null;
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return null;
  return d.toLocaleString('en-GB', {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    timeZone: 'UTC',
  });
}
