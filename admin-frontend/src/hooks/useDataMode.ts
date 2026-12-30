import { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';

export const DATA_MODE_CHANGED = 'samsync:data-mode';
export const dataModeChanged = () => window.dispatchEvent(new Event(DATA_MODE_CHANGED));

/** Issue #784: null until known. Anything but 'live' is locked. Asked again every 10 seconds, as another Admin can switch it. */
export function useDataMode(): string | null {
  const [mode, setMode] = useState<string | null>(null);
  useEffect(() => {
    let current = true;
    const load = () =>
      void adminApi
        .get<{ mode: string; available?: boolean }>('/api/data-mode')
        // The sample-data console has no database, so nothing is locked or unlocked there
        .then((s) => current && setMode(s.available === false ? 'sample' : s.mode))
        .catch(() => current && setMode('unknown'));
    load();
    const timer = window.setInterval(load, 10_000);
    window.addEventListener(DATA_MODE_CHANGED, load);
    return () => {
      current = false;
      window.clearInterval(timer);
      window.removeEventListener(DATA_MODE_CHANGED, load);
    };
  }, []);
  return mode;
}

export const isLocked = (mode: string | null) => mode !== 'live' && mode !== 'sample';

/** True for the API's 423 answer, so a page can leave that part out instead of showing an error. */
export const isLockedError = (e: unknown) => (e as { status?: number } | null)?.status === 423;
