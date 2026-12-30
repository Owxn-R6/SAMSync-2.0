import { useRole } from '../auth/RoleContext';
import { Account, ConsultancyProject, ConsultancyTask, RoleName, SamDocument, SupportCase } from '../types';
import type { ProblemSummary } from './problems';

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

/** Work linked to a Sync user is matched by id, otherwise by the person's name. */
const isMine = (me: Me, userId: string | null | undefined, name: string | undefined) =>
  me.id && userId ? userId === me.id : isMe(me, name);

export const isMyCase = (me: Me, c: SupportCase) => isMine(me, c.assignedUserId, c.assignedUser);

export const isMyProject = (me: Me, p: ConsultancyProject) => isMine(me, p.consultantUserId, p.consultant) || isMine(me, p.cjtUserId, p.cjt);

export const isMyTask = (me: Me, t: ConsultancyTask) => isMine(me, t.assignedUserId, t.assignedTo);

export const isMyDocument = (me: Me, d: SamDocument) => isMine(me, d.consultantUserId, d.consultant);

export const isMyProblem = (me: Me, p: ProblemSummary) => isMine(me, p.ownerUserId, p.ownerName ?? undefined);

export type HomeScope = 'mine' | 'team';

export const defaultHomeScope = (role: RoleName): HomeScope =>
  role === 'Support' || role === 'Consultant' || role === 'CJT' ? 'mine' : 'team';
