import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { AccountHealth, HealthRag, RoleName } from '../types';
import { orbitDate } from './orbitIndicators';

// There is one health score and it's ORBIT's: the same number and colour as ORBIT's own pages, never worked out here.
// Beside it are SAMSync's warning signs (issue #172), from cases, renewals, contacts and HOT history. They don't change the score.

export const HEALTH_BADGE: Record<HealthRag, string> = { Green: 'badge-green', Amber: 'badge-amber', Red: 'badge-red' };
export const HEALTH_DOT: Record<HealthRag, string> = { Green: 'dot-green', Amber: 'dot-amber', Red: 'dot-red' };

/** Every account's health keyed by account id, or just one account's when accountId is given. Empty while loading or offline. */
export function useAccountHealth(role: RoleName, accountId?: string, refreshKey?: string): Record<string, AccountHealth> {
  const [byId, setById] = useState<Record<string, AccountHealth>>({});
  useEffect(() => {
    let cancelled = false;
    const path = accountId !== undefined ? `/accounts/${encodeURIComponent(accountId)}/health` : '/accounts/health';
    fetchWithFallback<AccountHealth[] | AccountHealth | null>(path, role, null)
      .then((r) => {
        const list = Array.isArray(r.data) ? r.data : r.data ? [r.data] : [];
        if (!cancelled) setById(Object.fromEntries(list.map((h) => [h.accountId, h])));
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [role, accountId, refreshKey]);
  return byId;
}

export const firedSignals = (h: AccountHealth) => h.signals.filter((s) => s.fired);

/** Where the number came from: "Scored by ORBIT on 22 Dec 2026", or that it hasn't been yet. */
export const healthSource = (h: AccountHealth) => {
  if (h.score === null) return "ORBIT hasn't scored this customer yet.";
  const read = orbitDate(h.checkedAt);
  return read ? `Scored by ORBIT on ${read}.` : 'Scored by ORBIT.';
};

/** The hover text: where the score came from, then each warning sign, e.g. "Open P1/P2 cases: 2 open". */
export const healthSummary = (h: AccountHealth) => {
  const fired = firedSignals(h);
  return [healthSource(h), ...(fired.length === 0 ? ['No warning signs.'] : fired.map((s) => `${s.label}: ${s.value}`))].join('\n');
};

/** Red or Amber in ORBIT, or not scored yet but showing warning signs. A customer ORBIT says is healthy isn't at risk. */
export const isAtRisk = (h: AccountHealth) => (h.rag === null ? firedSignals(h).length > 0 : h.rag !== 'Green');

/** ORBIT's scores first, lowest at the top, then the ones it hasn't scored, most warning signs first. */
export const byRisk = (a: AccountHealth, b: AccountHealth) => {
  if (a.score !== null && b.score !== null) return a.score - b.score;
  if (a.score === null && b.score === null) return firedSignals(b).length - firedSignals(a).length;
  return a.score === null ? 1 : -1;
};
