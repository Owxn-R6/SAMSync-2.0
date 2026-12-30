// Issues #140 and #784: which database the rows on screen came from, 'live' or 'demo'. Null until the API has said, so
// nothing claims to be live before it is known. Every answer carries it, so it shows with the first rows.
import { useSyncExternalStore } from 'react';
import { draftKeeper } from '../utils/draftKeeper';

let mode: string | null = null;
const listeners = new Set<() => void>();

export function reportDataMode(next: string | null | undefined): void {
  if (!next || next === mode) return;
  if (mode) {
    // What is loaded belongs to the other database: start again rather than mix live and demo records on screen
    draftKeeper.clear();
    window.location.reload();
  }
  mode = next;
  listeners.forEach((notify) => notify());
}

/** For tests: back to not knowing. */
export function forgetDataMode(): void {
  mode = null;
}

const subscribe = (notify: () => void) => {
  listeners.add(notify);
  return () => void listeners.delete(notify);
};

export const useDataMode = (): string | null => useSyncExternalStore(subscribe, () => mode);
