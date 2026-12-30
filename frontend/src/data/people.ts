import type { AppUser } from '../types';

/** Picked to leave a name from before people were users (issue #486) as it is. */
export const KEEP_OLD_NAME = '__old__';

/** KEEP IN STEP with TeamWork in backend/SamSyncOrbit.SharedData/TeamWork.cs. */
export type WorkKind =
  | 'projects' | 'tasks' | 'projectTasks' | 'samSupport' | 'intelAnalyst' | 'l3' | 'cjtContact'
  | 'renewals' | 'cases' | 'accountPlans' | 'problems' | 'followUps' | 'projectCjt';

export const doesWork = (user: AppUser, kind: WorkKind) => user.workKinds?.includes(kind) ?? true;

/** A new project's CJT starts as whoever is signed in, when they're in Customer Journey. */
export const defaultCjt = (users: readonly AppUser[], meId?: string) =>
  users.find((u) => u.id === meId && u.isActive && u.canBeAssigned !== false && u.workKinds?.includes('projectCjt'))?.id ?? '';

export const NOBODY_FOR_CJT = 'Nobody is in the Customer Journey team yet. An Admin can add them in the Admin console.';

/**
 * Issue #486: who a person field offers. Active users who can be assigned this kind of work, by name, then whoever the record
 * already has when they're not one of those (they've left, can't be assigned, or are an old typed name), so it still shows.
 */
export function personOptions(users: readonly AppUser[], kind: WorkKind, userId?: string | null, name?: string | null) {
  const list = users
    .filter((u) => u.isActive && u.canBeAssigned !== false && doesWork(u, kind))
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
