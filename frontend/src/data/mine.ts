import { useRole } from '../auth/RoleContext';
import { Account, ConsultancyProject, ConsultancyTask, RoleName, SupportCase } from '../types';

/** The signed-in person, as the "Mine" filters see them. */
export interface Me {
  id?: string;
  name: string;
}

export function useMe(): Me {
  const { user, currentUserName, isAuthenticatedMode } = useRole();
  // Demo mode can show another person's name over the signed-in id, so only the name counts there.
  return { id: isAuthenticatedMode ? user?.id : undefined, name: currentUserName };
}

// Names drop a trailing "(...)" the same way new projects do (ConsultancyPage).
const normalise = (name?: string) => (name ?? '').replace(/\s*\([^)]*\)\s*$/, '').trim().toLowerCase();

const isMe = (me: Me, ...names: (string | undefined)[]) =>
  names.some((n) => normalise(n) !== '' && normalise(n) === normalise(me.name));

export const isMyAccount = (me: Me, a: Account) =>
  isMe(me, a.samSupportOwner, a.intelligenceAnalyst, a.accountManager, a.itxmSpecialist, a.l3Escalation);

/** A case linked to a SAMSync user is matched by id, otherwise by the assignee's name. */
export const isMyCase = (me: Me, c: SupportCase) =>
  me.id && c.assignedUserId ? c.assignedUserId === me.id : isMe(me, c.assignedUser);

export const isMyProject = (me: Me, p: ConsultancyProject) => isMe(me, p.consultant, p.ownerName);

export const isMyTask = (me: Me, t: ConsultancyTask) => isMe(me, t.assignedTo);

export type HomeScope = 'mine' | 'team';

export const defaultHomeScope = (role: RoleName): HomeScope =>
  role === 'Support' || role === 'Consultant' || role === 'CJT' ? 'mine' : 'team';
