import { useSyncExternalStore } from 'react';

// Where ORBIT is, so pages can link to it. Layout learns it from /api/health (orbitUrl) and passes it on here.
// ORBIT opens the customer itself: it reads #account=<id> once you're signed in there.
// KEEP IN STEP with ORBIT's side: orbit/web/northstar/shared/samsync.js (WANT and samsyncLink)
let orbitSite: string | null = null;
const listeners = new Set<() => void>();

export function setOrbitSite(url: string | null): void {
  if (url === orbitSite) return;
  orbitSite = url;
  listeners.forEach((l) => l());
}

export function useOrbitSite(): string | null {
  return useSyncExternalStore(
    (l) => {
      listeners.add(l);
      return () => listeners.delete(l);
    },
    () => orbitSite,
  );
}

// ORBIT's page for one account, or null when it can't be linked: no ORBIT address, or an id that isn't a database id (the demo's made-up ones)
export function orbitAccountUrl(site: string | null, accountId: string | undefined): string | null {
  if (!site || !accountId || !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(accountId)) return null;
  try {
    const u = new URL(site);
    if (u.protocol !== 'https:' && u.hostname !== 'localhost') return null;
    u.hash = `account=${accountId.toLowerCase()}`;
    return u.href;
  } catch {
    return null;
  }
}
