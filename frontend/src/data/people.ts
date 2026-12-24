import type { AppUser } from '../types';

/** Picked to leave a name from before people were users (issue #486) as it is. */
export const KEEP_OLD_NAME = '__old__';

/**
 * Issue #486: who a person field offers. Active users who can be assigned work, by name, then whoever the record
 * already has when they're not one of those (they've left, can't be assigned, or are an old typed name), so it still shows.
 */
export function personOptions(users: readonly AppUser[], userId?: string | null, name?: string | null) {
  const list = users
    .filter((u) => u.isActive && u.canBeAssigned !== false)
    .sort((a, b) => a.fullName.localeCompare(b.fullName))
    .map((u) => ({ value: u.id, label: u.fullName }));
  if (userId && !list.some((o) => o.value === userId)) {
    const saved = users.find((u) => u.id === userId);
    const why = !saved ? 'no longer in Sync' : saved.isActive ? "can't be assigned" : 'has left';
    list.push({ value: userId, label: `${saved?.fullName ?? name ?? 'Unknown'} (${why})` });
  } else if (!userId && name?.trim()) {
    list.push({ value: KEEP_OLD_NAME, label: `${name} (not a Sync user)` });
  }
  return list;
}
