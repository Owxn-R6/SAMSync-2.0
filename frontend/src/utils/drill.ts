// Issue #677: every number opens the records behind it.

export interface DrillRecord {
  id: string;
  label: string;
  to?: string;
}

/** The accessible name of anything that opens records, e.g. "12 open cases — show them". */
export const showThem = (count: number | string, what: string) => `${count} ${what}${showSuffix(count)}`;

/** For a control that shows words: its name is those words followed by this (axe: label-content-name-mismatch). */
export const showSuffix = (count: number | string) => ` — show ${String(count) === '1' ? 'it' : 'them'}`;

/** Moves to the list a number just filtered, for people who can't see it change. */
export const goToList = (id: string) => requestAnimationFrame(() => document.getElementById(id)?.focus());
