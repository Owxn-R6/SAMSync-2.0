import { Account, AccountActivity, AccountRenewal, CalendarEventItem, ConsultancyProject, ConsultancyTask, renewalNeedsFollowUp, SupportCase } from '../types';
import { OverduePlanEntry } from './accountPlans';
import { isoDay, myDueFollowUps } from './activities';
import { isMyAccount, isMyCase, isMyTask, Me } from './mine';
import { formatDate } from '../utils/localDate';

// Issue #655: Home's "My work", one list of the person's own things grouped by how soon they need doing.

/** A case past, or near, its response limit (GET /api/reports/sla-watch). Working hours. */
export interface SlaWatch {
  id: string;
  hoursQuiet: number;
  limitHours: number;
}

export interface WorkRow {
  key: string;
  what: string;
  customer: string;
  /** Due date or age, in words. */
  due: string;
  to: string;
  late?: boolean;
  /** Orders the rows inside a group. */
  sort: string;
}

export type WorkGroup = 'now' | 'today' | 'soon' | 'later';

export interface WorkInput {
  accounts: Account[];
  renewals: AccountRenewal[];
  cases: SupportCase[];
  projects: ConsultancyProject[];
  tasks: ConsultancyTask[];
  sla: SlaWatch[];
  followUps: AccountActivity[];
  planReviews: OverduePlanEntry[];
  events: CalendarEventItem[];
}

export const RENEWAL_SOON_DAYS = 90;
export const RENEWAL_LATER_DAYS = 180;
const SOON_DAYS = 7;

export function myWork(me: Me, data: WorkInput, now = new Date()): Record<WorkGroup, WorkRow[]> {
  const groups: Record<WorkGroup, WorkRow[]> = { now: [], today: [], soon: [], later: [] };
  const today = isoDay(now);
  const soon = isoDay(now, SOON_DAYS);
  const mine = new Map(data.accounts.filter((a) => !a.isRetired && isMyAccount(me, a)).map((a) => [a.id, a]));

  // Anything with a due date: overdue is Now, then Today, the next week, and Later.
  const dated = (date: string, row: Omit<WorkRow, 'due' | 'sort' | 'late'>) => {
    const group: WorkGroup = !date ? 'later' : date < today ? 'now' : date === today ? 'today' : date <= soon ? 'soon' : 'later';
    const due = !date ? 'No date' : date < today ? `Overdue since ${formatDate(date)}` : date === today ? 'Due today' : `Due ${formatDate(date)}`;
    groups[group].push({ ...row, due, sort: date || '9999', late: group === 'now' });
  };

  const sla = new Map(data.sla.map((s) => [s.id, s]));
  for (const c of data.cases) {
    const s = sla.get(c.id);
    if (!s || !c.isActive || !isMyCase(me, c)) continue;
    const over = s.hoursQuiet - s.limitHours;
    const hours = Math.round(Math.abs(over) * 10) / 10;
    groups.now.push({
      key: `case-${c.id}`,
      what: `${c.caseNumber} ${c.shortDescription}`,
      customer: c.accountName,
      due: over >= 0 ? `Response overdue by ${hours} working hours` : `Response due in ${hours} working hours`,
      to: `/cases/${c.id}`,
      late: over >= 0,
      // Furthest past the limit first, ahead of everything else in Now
      sort: ` ${String(1e6 - Math.round(over * 10)).padStart(8, '0')}`,
    });
  }

  for (const a of mine.values()) {
    if (!a.isHotCustomer) continue;
    groups.now.push({
      key: `hot-${a.id}`,
      what: `HOT escalation: ${a.hotEscalationLevel || 'Priority Watch'}`,
      customer: a.name,
      due: a.hotSince ? `HOT since ${formatDate(a.hotSince)}` : 'HOT now',
      to: `/accounts/${a.id}?tab=hot`,
      late: true,
      sort: ' ~',
    });
  }

  const projects = new Map(data.projects.map((p) => [p.id, p]));
  for (const t of data.tasks) {
    if (t.status === 'Completed' || !isMyTask(me, t)) continue;
    const date = t.bookedDate?.slice(0, 10) ?? '';
    dated(date, {
      key: `task-${t.id}`,
      what: `Task: ${t.taskName}`,
      customer: projects.get(t.projectId)?.accountName ?? t.projectName,
      to: `/consultancy/${t.projectId}?tab=tasks`,
    });
  }

  for (const f of myDueFollowUps(data.followUps, me.name, now)) {
    dated(f.followUpDate!, {
      key: `followup-${f.id}`,
      what: `Follow up: ${f.summary}`,
      customer: data.accounts.find((a) => a.id === f.accountId)?.name ?? 'Customer',
      to: `/accounts/${f.accountId}`,
    });
  }

  for (const r of data.renewals) {
    if (!mine.has(r.accountId)) continue;
    const to = `/accounts/${r.accountId}?tab=renewals`;
    if (renewalNeedsFollowUp(r)) {
      dated(r.nextActionDue!, { key: `action-${r.id}`, what: `Renewal follow-up: ${r.nextAction || 'Follow up'}`, customer: r.accountName, to });
    }
    const settled = r.outcome === 'Renewed' || r.outcome === 'Lost';
    if (settled || r.expired || r.endDate < today || r.endDate > isoDay(now, RENEWAL_LATER_DAYS)) continue;
    groups[r.endDate <= isoDay(now, RENEWAL_SOON_DAYS) ? 'soon' : 'later'].push({
      key: `renewal-${r.id}`,
      what: r.noticeServed ? 'Renewal (notice served)' : 'Renewal',
      customer: r.accountName,
      due: `Ends ${formatDate(r.endDate)}`,
      to,
      sort: r.endDate,
    });
  }

  for (const p of data.planReviews) {
    groups.now.push({
      key: `plan-${p.accountId}-${p.itemId ?? 'qbr'}`,
      what: p.kind === 'QBR' ? 'QBR' : `Plan review: ${p.title}`,
      customer: p.accountName,
      due: `Overdue since ${formatDate(p.dueDate)}`,
      to: `/accounts/${p.accountId}?tab=plan`,
      late: true,
      sort: p.dueDate,
    });
  }

  // Meetings only: the calendar's other entries (renewals, projects, tasks) are already listed above.
  const myName = me.name.trim().toLowerCase();
  for (const e of data.events) {
    if (e.scheduledDate !== today || (e.source !== 'Manual' && e.source !== 'Preplanned')) continue;
    if (e.status === 'Cancelled' || e.status === 'Completed') continue;
    const invited = e.ownerName?.trim().toLowerCase() === myName || (!!myName && !!e.attendees?.toLowerCase().split(/[,;\n]/).some((a) => a.trim() === myName));
    if (!invited && !mine.has(e.accountId)) continue;
    groups.today.push({
      key: `meeting-${e.id}`,
      what: e.title,
      customer: e.accountName,
      due: e.startTime ? `Today at ${e.startTime}` : 'Today',
      to: '/calendar',
      sort: `${today} ${e.startTime ?? ''}`,
    });
  }

  for (const rows of Object.values(groups)) rows.sort((a, b) => (a.sort < b.sort ? -1 : a.sort > b.sort ? 1 : 0));
  return groups;
}
