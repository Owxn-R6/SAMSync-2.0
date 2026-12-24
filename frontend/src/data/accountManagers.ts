// Issue #489: the Account Manager type-ahead's suggestions. Names already used on customers (db/099 keeps the list) that
// contain what was typed, or are close to it, so "Jon Smth" still finds "John Smith". Any other text is still allowed.

/** Trimmed, one space between words, lower case: how db/099 tells two spellings of one name apart. */
export const accountManagerKey = (name: string) => name.trim().replace(/\s+/g, ' ').toLowerCase();

function distance(a: string, b: string): number {
  let prev = Array.from({ length: b.length + 1 }, (_, j) => j);
  for (let i = 1; i <= a.length; i++) {
    const row = [i];
    for (let j = 1; j <= b.length; j++) row[j] = Math.min(prev[j] + 1, row[j - 1] + 1, prev[j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
    prev = row;
  }
  return prev[b.length];
}

/** The best matches first: names containing the text, then names a typo or two away (against the same length of the name). */
export function suggestAccountManagers(names: readonly string[], typed: string, limit = 8): string[] {
  const t = accountManagerKey(typed);
  if (!t) return names.slice(0, limit);
  const allowed = t.length < 4 ? 0 : t.length < 8 ? 1 : 2;
  return names
    .map((name) => {
      const k = accountManagerKey(name);
      if (k === t) return { name, score: -1 };
      if (k.includes(t)) return { name, score: 0 };
      const d = Math.min(distance(t, k.slice(0, t.length)), distance(t, k.slice(0, t.length + 1)), distance(t, k));
      return { name, score: d <= allowed ? d : Infinity };
    })
    .filter((s) => s.score !== Infinity)
    .sort((a, b) => a.score - b.score || a.name.localeCompare(b.name))
    .slice(0, limit)
    .map((s) => s.name);
}
