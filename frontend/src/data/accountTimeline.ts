import { AccountActivity, AccountRenewal, ConsultancyProject, HotCustomerPeriod, SamDocument, SupportCase, TimelineNote } from '../types';
import { formatNoteTime } from '../utils/noteTime';

export const TIMELINE_TYPES = ['Cases', 'HOT', 'Renewals', 'Projects', 'Documents', 'Notes', 'Activities'] as const;
export type TimelineType = (typeof TIMELINE_TYPES)[number];

export interface TimelineEntry {
  key: string;
  type: TimelineType;
  /** yyyy-MM-dd, optionally followed by a time. */
  date: string;
  title: string;
  detail: string;
  /** The record's own page, or the account tab that shows it. */
  link: { to: string } | { tab: 'renewals' | 'hot' | 'summary' };
}

export interface TimelineSources {
  cases: SupportCase[];
  hotHistory: HotCustomerPeriod[];
  renewals: AccountRenewal[];
  projects: ConsultancyProject[];
  documents: SamDocument[];
  notes: TimelineNote[];
  activities: AccountActivity[];
}

/** One customer's dated events, newest first. An event with no date is left out. No money fields go in. */
export function buildAccountTimeline(accountId: string, src: TimelineSources, today: string): TimelineEntry[] {
  const out: TimelineEntry[] = [];
  const add = (
    key: string,
    type: TimelineType,
    date: string | null | undefined,
    title: string,
    detail: string | null | undefined,
    link: TimelineEntry['link'],
  ) => {
    if (date && /^\d{4}-\d{2}-\d{2}/.test(date)) out.push({ key, type, date, title, detail: detail ?? '', link });
  };
  const mine = <T extends { accountId: string }>(rows: T[]) => rows.filter((r) => r.accountId === accountId);

  for (const c of mine(src.cases)) {
    const link = { to: `/cases/${c.id}` };
    add(`case-open-${c.id}`, 'Cases', c.openedAt, `Case ${c.caseNumber} opened`, c.shortDescription, link);
    add(`case-closed-${c.id}`, 'Cases', c.closedAt, `Case ${c.caseNumber} closed`, c.shortDescription, link);
  }
  for (const h of mine(src.hotHistory)) {
    add(`hot-on-${h.id}`, 'HOT', h.startedAt, 'Made HOT', h.reason || 'No reason recorded', { tab: 'hot' });
    add(`hot-off-${h.id}`, 'HOT', h.endedAt, 'Taken off HOT', h.resolution || 'No resolution given', { tab: 'hot' });
  }
  for (const r of mine(src.renewals)) {
    // Notice served has no date of its own, so it is noted on the start and end entries.
    const detail = `${r.dealLength}, ${r.billingSchedule}${r.noticeServed ? '. Notice served' : ''}`;
    // Start and end dates still to come have not happened yet.
    if (r.startDate <= today) add(`renewal-start-${r.id}`, 'Renewals', r.startDate, 'Renewal started', detail, { tab: 'renewals' });
    if (r.endDate <= today) add(`renewal-end-${r.id}`, 'Renewals', r.endDate, 'Renewal ended', detail, { tab: 'renewals' });
  }
  // Projects store no completion date, so only the booked date appears.
  for (const p of mine(src.projects)) {
    add(`project-${p.id}`, 'Projects', p.bookedDate, `Project booked: ${p.projectName}`, `${p.workType}, ${p.status}`, {
      to: `/consultancy/${p.id}`,
    });
  }
  for (const d of mine(src.documents)) {
    if (d.status === 'Final') {
      add(`doc-${d.id}`, 'Documents', d.documentDate, `Document finalised: ${d.documentName}`, d.format, { to: `/documents/${d.id}` });
    }
  }
  for (const n of src.notes) {
    if (n.entityType === 'Account' && n.entityId === accountId) {
      add(`note-${n.id}`, 'Notes', formatNoteTime(n.createdAt), `Note by ${n.authorName}`, n.body, { tab: 'summary' });
    }
  }
  for (const a of mine(src.activities)) {
    const detail = a.outcome ? `${a.summary}\nOutcome: ${a.outcome}` : a.summary;
    add(`activity-${a.id}`, 'Activities', a.date, `${a.type} logged by ${a.authorName}`, detail, { tab: 'summary' });
  }

  const sortable = (e: TimelineEntry) => e.date.replace(' ', 'T');
  return out.sort((a, b) => sortable(b).localeCompare(sortable(a)));
}
