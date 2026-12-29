import { describe, expect, it } from 'vitest';
import { myWork, WorkInput } from './myWork';

const me = { name: 'Kim Example' };
const now = new Date('2026-12-10T12:00:00');
const base: WorkInput = { accounts: [], renewals: [], cases: [], projects: [], tasks: [], sla: [], followUps: [], planReviews: [], events: [] };
const work = (data: Partial<Record<keyof WorkInput, unknown[]>>) => myWork(me, { ...base, ...data } as WorkInput, now);
const keys = (g: ReturnType<typeof myWork>) => Object.fromEntries(Object.entries(g).map(([k, v]) => [k, v.map((r) => r.key)]));

const accounts = [
  { id: 'a1', name: 'Contoso', samSupportOwner: 'Kim Example', isHotCustomer: true },
  { id: 'a2', name: 'Fabrikam', samSupportOwner: 'Someone Else', isHotCustomer: true },
  { id: 'a3', name: 'Gone Co', samSupportOwner: 'Kim Example', isHotCustomer: true, isRetired: true },
];
const task = (id: string, bookedDate: string, more = {}) => ({ id, projectId: 'p1', taskName: id, bookedDate, status: 'New', assignedTo: 'Kim Example', ...more });
const renewal = (id: string, endDate: string, more = {}) => ({ id, accountId: 'a1', accountName: 'Contoso', endDate, expired: false, ...more });

describe('myWork', () => {
  it('puts my tasks in groups by due date, and leaves out done and other people\'s', () => {
    const g = work({
      tasks: [
        task('late', '2026-12-09'), task('today', '2026-12-10'), task('week', '2026-12-17'), task('far', '2026-12-18'), task('undated', ''),
        task('done', '2026-12-01', { status: 'Completed' }), task('theirs', '2026-12-01', { assignedTo: 'Someone Else' }),
      ],
    });
    expect(keys(g)).toEqual({ now: ['task-late'], today: ['task-today'], soon: ['task-week'], later: ['task-far', 'task-undated'] });
    expect(g.now[0].to).toBe('/consultancy/p1?tab=tasks');
  });

  it('lists my cases past or near the limit, worst first, then HOT customers of mine', () => {
    const c = (id: string, assignedUser = 'Kim Example') => ({ id, caseNumber: id, shortDescription: '', accountName: 'Contoso', assignedUser, isActive: true });
    const g = work({
      accounts,
      cases: [c('near'), c('over'), c('fine'), c('theirs', 'Someone Else')],
      sla: [{ id: 'near', hoursQuiet: 3, limitHours: 4 }, { id: 'over', hoursQuiet: 9, limitHours: 4 }, { id: 'theirs', hoursQuiet: 9, limitHours: 4 }],
    });
    expect(g.now.map((r) => r.key)).toEqual(['case-over', 'case-near', 'hot-a1']);
    expect(g.now[0].due).toBe('Response overdue by 5 working hours');
    expect(g.now[1].due).toBe('Response due in 1 working hours');
  });

  it('puts renewals on my customers in Soon up to 90 days and Later up to 180', () => {
    const g = work({
      accounts,
      renewals: [
        renewal('soon', '2027-03-10'), renewal('later', '2027-03-11'), renewal('far', '2027-12-01'), renewal('settled', '2027-01-01', { outcome: 'Renewed' }),
        renewal('theirs', '2027-01-01', { accountId: 'a2' }), renewal('chase', '2028-01-01', { nextActionDue: '2026-12-10', nextAction: 'Quote' }),
      ],
    });
    expect(keys(g).soon).toEqual(['renewal-soon']);
    expect(keys(g).later).toEqual(['renewal-later']);
    expect(keys(g).today).toEqual(['action-chase']);
  });

  it('lists today\'s meetings I\'m in or for my customers, and overdue plan reviews in Now', () => {
    const event = (id: string, more = {}) => ({ id, accountId: 'a2', accountName: 'Fabrikam', title: id, source: 'Manual', status: 'Planned', scheduledDate: '2026-12-10', ...more });
    const g = work({
      accounts,
      events: [
        event('mine', { ownerName: 'Kim Example' }), event('invited', { attendees: 'Kim Example, A N Other' }), event('customer', { accountId: 'a1' }),
        event('theirs'), event('namesake', { attendees: 'Kim Examples' }), event('task', { accountId: 'a1', source: 'ConsultancyTask' }), event('cancelled', { accountId: 'a1', status: 'Cancelled' }),
      ],
      planReviews: [{ accountId: 'a1', accountName: 'Contoso', kind: 'QBR', title: '', dueDate: '2026-12-01' }],
    });
    expect(keys(g).today.sort()).toEqual(['meeting-customer', 'meeting-invited', 'meeting-mine']);
    expect(keys(g).now).toContain('plan-a1-qbr');
  });
});
