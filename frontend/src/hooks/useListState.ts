import { Dispatch, SetStateAction, useEffect, useState } from 'react';

// Kept in memory only (never in browser storage), so a list's search and filters survive opening a record and coming back,
// and are gone after a reload or sign-out.
const remembered = new Map<string, unknown>();

/** useState that a list page gets back when it is opened again in this tab. `key` must be unique per list and field; null remembers nothing. */
export function useListState<T>(key: string | null, initial: T): [T, Dispatch<SetStateAction<T>>] {
  const [value, setValue] = useState<T>(() => (key !== null && remembered.has(key) ? (remembered.get(key) as T) : initial));
  useEffect(() => {
    if (key !== null) remembered.set(key, value);
  }, [key, value]);
  return [value, setValue];
}

/** Forgets every remembered list state, e.g. when someone signs out. */
export function forgetListState(): void {
  remembered.clear();
}
