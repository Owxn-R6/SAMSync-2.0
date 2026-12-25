import { describe, expect, it } from 'vitest';
import { buildAccountTimeline, TimelineSources } from './accountTimeline';

const src = {
  cases: [
    { id: 'c1', accountId: 'a1', caseNumber: 'CS1', shortDescription: 'Broken', openedAt: '2026-01-02', closedAt: '2026-03-01' },
    { id: 'c2', accountId: 'a1', caseNumber: 'CS2', shortDescription: 'Still open', openedAt: '2026-02-01' },
    { id: 'c3', accountId: 'other', caseNumber: 'CS3', openedAt: '2026-02-01' },
  ],
  hotHistory: [{ id: 'h1', accountId: 'a1', startedAt: '2026-04-01T10:00:00Z', endedAt: '2026-04-05T10:00:00Z', reason: 'Outage', resolution: 'Fixed' }],
  renewals: [
    { id: 'r1', accountId: 'a1', startDate: '2025-05-01', endDate: '2026-05-01', dealLength: '1 Year', billingSchedule: 'Annual', noticeServed: true, noticeServedAt: '2026-03-15T12:00:00Z' },
    { id: 'r2', accountId: 'a1', startDate: '2027-01-01', endDate: '2028-01-01', dealLength: '1 Year', billingSchedule: 'Annual', noticeServed: false },
  ],
  projects: [
    { id: 'p1', accountId: 'a1', projectName: 'Upgrade', bookedDate: '2026-06-01', workType: 'Upgrade', status: 'Completed', revenue: 999, grossProfit: 888, completedAt: '2026-10-01T12:00:00Z' },
    { id: 'p2', accountId: 'a1', projectName: 'Undated', bookedDate: '' },
  ],
  documents: [
    { id: 'd1', accountId: 'a1', documentName: 'HC', documentDate: '2026-07-01', status: 'Final', format: 'Custom' },
    { id: 'd2', accountId: 'a1', documentName: 'WIP', documentDate: '2026-07-02', status: 'Draft', format: 'Custom' },
  ],
  notes: [
    { id: 'n1', entityType: 'Account', entityId: 'a1', authorName: 'Sam', body: 'Called', createdAt: '2026-08-01 09:00' },
    { id: 'n2', entityType: 'Case', entityId: 'a1', authorName: 'Sam', body: 'x', createdAt: '2026-08-02 09:00' },
  ],
  activities: [
    { id: 'a1', accountId: 'a1', type: 'Call', date: '2026-09-01', authorName: 'Sam', summary: 'Rang', outcome: 'Agreed' },
    { id: 'a2', accountId: 'other', type: 'Call', date: '2026-09-02', authorName: 'Sam', summary: 'x', outcome: '' },
  ],
} as unknown as TimelineSources;

describe('buildAccountTimeline', () => {
  const entries = buildAccountTimeline('a1', src, '2026-12-22');

  it('merges every event type, newest first, skipping missing and future dates, drafts and other records', () => {
    expect(entries.map((e) => e.key)).toEqual([
      'project-done-p1',
      'activity-a1',
      'note-n1',
      'doc-d1',
      'project-p1',
      'renewal-end-r1',
      'hot-off-h1',
      'hot-on-h1',
      'renewal-notice-r1',
      'case-closed-c1',
      'case-open-c2',
      'case-open-c1',
      'renewal-start-r1',
    ]);
  });

  it('carries the reason, resolution, notice and record link, and no money', () => {
    const by = Object.fromEntries(entries.map((e) => [e.key, e]));
    expect(by['activity-a1'].detail).toBe('Rang\nOutcome: Agreed');
    expect(by['hot-on-h1'].detail).toBe('Outage');
    expect(by['hot-off-h1'].detail).toBe('Fixed');
    expect(by['renewal-end-r1'].detail).toContain('Notice served');
    expect(by['case-open-c1'].link).toEqual({ to: '/cases/c1' });
    expect(by['project-done-p1']).toMatchObject({ title: 'Project completed: Upgrade', link: { to: '/consultancy/p1' } });
    expect(by['project-done-p1'].date).toMatch(/^2026-10-01 \d\d:\d\d$/);
    expect(by['renewal-notice-r1']).toMatchObject({ title: 'Renewal notice served', link: { tab: 'renewals' } });
    expect(JSON.stringify(entries)).not.toMatch(/999|888/);
  });
});
