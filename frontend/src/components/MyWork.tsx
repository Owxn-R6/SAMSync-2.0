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

const SHOWN = 5;

const Rows: React.FC<{ rows: WorkRow[]; empty: string }> = ({ rows, empty }) => {
  const [all, setAll] = useState(false);
  if (rows.length === 0) return <p className="my-work-empty">{empty}</p>;
  const shown = all ? rows : rows.slice(0, SHOWN);
  return (
    <>
      <ul className="triage-list">
        {shown.map((r) => (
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
      {rows.length > SHOWN && (
        <button type="button" className="btn btn-ghost my-work-more" onClick={() => setAll(!all)} aria-expanded={all}>
          {all ? 'Show fewer' : `Show all ${rows.length}`}
        </button>
      )}
    </>
  );
};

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
  const clear = GROUPS.every((g) => groups[g.key].length === 0);

  return (
    <section className="card my-work" aria-labelledby="my-work-title">
      <div className="card-header">
        <h2 id="my-work-title">My work</h2>
        {clear && <p className="my-work-clear">You&apos;re all clear: nothing breaching, due today or coming up soon.</p>}
      </div>
      {(!clear || failed.length > 0 || groups.later.length > 0) && (
        <div className="card-body">
          {failed.length > 0 && <p role="status">Couldn&apos;t load your {failed.join(', ')}.</p>}
          {!clear && (
            // Groups with work share the row; empty ones shrink to a short note beside them
            <div className="my-work-groups">
              {GROUPS.map((g) => (
                <section
                  key={g.key}
                  aria-labelledby={`my-work-${g.key}`}
                  className={groups[g.key].length ? 'my-work-group' : 'my-work-group is-empty'}
                >
                  <h3 id={`my-work-${g.key}`}>
                    {g.title}
                    {groups[g.key].length > 0 && <span className="my-work-count"> ({groups[g.key].length})</span>}
                  </h3>
                  <Rows rows={groups[g.key]} empty={g.empty} />
                </section>
              ))}
            </div>
          )}
          {groups.later.length > 0 && (
            <details>
              <summary>Later ({groups.later.length})</summary>
              <Rows rows={groups.later} empty="Nothing further out." />
            </details>
          )}
        </div>
      )}
    </section>
  );
};
