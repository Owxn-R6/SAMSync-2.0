import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { AccountHealth, HealthRag, RoleName } from '../types';

// Issue #172: each account's Red/Amber/Green health, worked out by the API from cases, renewals, contacts and HOT history.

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

/** "Open P1/P2 cases: 2 open (-25)" for each signal that fired, for hover text. */
export const healthSummary = (h: AccountHealth) =>
  firedSignals(h).length === 0
    ? 'No warning signals'
    : firedSignals(h)
        .map((s) => `${s.label}: ${s.value} (-${s.points})`)
        .join('\n');
