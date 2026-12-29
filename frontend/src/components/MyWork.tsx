import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { OverduePlanEntry } from '../data/accountPlans';
import { FOLLOW_UP_WINDOW_DAYS, isoDay } from '../data/activities';
import { useMe } from '../data/mine';
import { myWork, SlaWatch, WorkRow } from '../data/myWork';
import { AccountActivity, CalendarEventItem } from '../types';

/** A list the data provider doesn't hold. Empty until it loads. */
function useList<T>(path: string): { rows: T[]; failed: boolean } {
  const { role } = useRole();
  const reconnects = useReconnectCount();
  const [state, setState] = useState<{ rows: T[]; failed: boolean }>({ rows: [], failed: false });
  useEffect(() => {
    let live = true;
    apiJson<T[]>(path, role)
      .then((rows) => live && setState({ rows: Array.isArray(rows) ? rows : [], failed: false }))
      .catch(() => live && setState((s) => ({ ...s, failed: true })));
    return () => {
      live = false;
    };
  }, [path, role, reconnects]);
  return state;
}

const Rows: React.FC<{ rows: WorkRow[]; empty: string }> = ({ rows, empty }) =>
  rows.length === 0 ? (
    <p className="my-work-empty">{empty}</p>
  ) : (
    <ul className="triage-list">
      {rows.map((r) => (
        <li key={r.key}>
          <Link to={r.to} className="triage-item">
            <div>
              <div className="triage-item-title">{r.what}</div>
              <div className="triage-item-meta">{r.customer}</div>
            </div>
            <span className="status-inline">
              {r.late && <span className="status-dot dot-red" aria-hidden="true" />}
              <span>{r.due}</span>
            </span>
          </Link>
        </li>
      ))}
    </ul>
  );

const GROUPS = [
  { key: 'now', title: 'Now', empty: 'Nothing is breaching, HOT or overdue.' },
  { key: 'today', title: 'Today', empty: 'Nothing else due today and no meetings.' },
  { key: 'soon', title: 'Soon', empty: 'Nothing coming up soon.' },
] as const;

export const MyWork: React.FC = () => {
  const data = useSamSyncData();
  const me = useMe();
  const today = isoDay(new Date());
  const sla = useList<SlaWatch>('/reports/sla-watch');
  const followUps = useList<AccountActivity>(`/activities?followUpDueBy=${isoDay(new Date(), FOLLOW_UP_WINDOW_DAYS)}`);
  const planReviews = useList<OverduePlanEntry>('/account-plans/overdue?mine=true');
  const events = useList<CalendarEventItem>(`/calendar/events?from=${today}&to=${today}`);

  const groups = myWork(me, {
    accounts: data.accounts,
    renewals: data.renewals,
    cases: data.cases,
    projects: data.projects,
    tasks: data.tasks ?? [],
    sla: sla.rows,
    followUps: followUps.rows,
    planReviews: planReviews.rows,
    events: events.rows,
  });
  const failed = [
    sla.failed && 'case response times',
    followUps.failed && 'follow-ups',
    planReviews.failed && 'QBRs and plan reviews',
    events.failed && 'meetings',
  ].filter(Boolean);

  return (
    <section className="card my-work" aria-labelledby="my-work-title">
      <div className="card-header">
        <h2 id="my-work-title">My work</h2>
      </div>
      <div className="card-body">
        {failed.length > 0 && <p role="status">Couldn&apos;t load your {failed.join(', ')}.</p>}
        {GROUPS.map((g) => (
          <section key={g.key} aria-labelledby={`my-work-${g.key}`}>
            <h3 id={`my-work-${g.key}`}>{g.title}</h3>
            <Rows rows={groups[g.key]} empty={g.empty} />
          </section>
        ))}
        <details>
          <summary>Later ({groups.later.length})</summary>
          <Rows rows={groups.later} empty="Nothing further out." />
        </details>
      </div>
    </section>
  );
};
