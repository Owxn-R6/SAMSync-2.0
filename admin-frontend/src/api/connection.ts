// Issue #29: one shared answer to "is the API reachable?". A failed call asks here; while the health check fails the
// app shows a banner and checks every 10s, and when it passes again, everything using useReconnectCount reloads.
import { useSyncExternalStore } from 'react';

const POLL_MS = 10_000;

let down = false;
let reconnects = 0;
let timer: ReturnType<typeof setInterval> | undefined;
let probing: Promise<void> | null = null;
const listeners = new Set<() => void>();

function setDown(next: boolean): void {
  if (next === down) return;
  down = next;
  if (down) {
    timer = setInterval(() => void checkConnection(), POLL_MS);
  } else {
    clearInterval(timer);
    reconnects += 1;
  }
  listeners.forEach((notify) => notify());
}

export function checkConnection(): Promise<void> {
  probing ??= (async () => {
    try {
      const res = await fetch('/api/health', { cache: 'no-store', signal: AbortSignal.timeout(8_000) });
      setDown(!res.ok);
    } catch {
      setDown(true);
    } finally {
      probing = null;
    }
  })();
  return probing;
}

if (typeof window !== 'undefined') window.addEventListener('offline', () => void checkConnection());

const subscribe = (notify: () => void) => {
  listeners.add(notify);
  return () => void listeners.delete(notify);
};

export const useApiDown = (): boolean => useSyncExternalStore(subscribe, () => down);

/** Goes up each time the API comes back. Add it to a load effect's dependencies to run that load again. */
export const useReconnectCount = (): number => useSyncExternalStore(subscribe, () => reconnects);
