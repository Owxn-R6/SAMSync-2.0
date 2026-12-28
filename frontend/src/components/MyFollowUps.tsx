import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { FOLLOW_UP_WINDOW_DAYS, isoDay, myDueFollowUps } from '../data/activities';
import { AccountActivity } from '../types';

/** Home card: the signed-in person's follow-ups that are overdue or due soon. Hidden when there are none. */
export const MyFollowUps: React.FC = () => {
  const { role, currentUserName } = useRole();
  const { accounts } = useSamSyncData();
  const [activities, setActivities] = useState<AccountActivity[]>([]);
  const [failed, setFailed] = useState(false);

  const reconnects = useReconnectCount();
  useEffect(() => {
    apiJson<AccountActivity[]>(`/activities?followUpDueBy=${isoDay(new Date(), FOLLOW_UP_WINDOW_DAYS)}`, role)
      .then((rows) => {
        setActivities(rows);
        setFailed(false);
      })
      .catch(() => setFailed(true));
  }, [role, reconnects]);

  const mine = myDueFollowUps(activities, currentUserName);
  if (!failed && mine.length === 0) return null;
  const today = isoDay(new Date());

  return (
    <div className="card">
      <div className="card-header">
        <h2>My follow-ups</h2>
      </div>
      <div className="card-body">
        {failed ? (
          <p style={{ margin: 0 }}>Couldn&apos;t load your follow-ups.</p>
        ) : (
          <div className="triage-list">
            {mine.map((a) => (
              <Link key={a.id} to={`/accounts/${a.accountId}`} className="triage-item">
                <div>
                  <div className="triage-item-title">{accounts.find((x) => x.id === a.accountId)?.name ?? 'Customer'}</div>
                  <div className="triage-item-meta">
                    {a.type} on {a.date} &bull; {a.summary}
                  </div>
                </div>
                <span className="status-inline">
                  <span className={`status-dot ${a.followUpDate! < today ? 'dot-red' : 'dot-amber'}`} aria-hidden="true" />
                  <span>
                    {a.followUpDate! < today ? 'Overdue' : 'Due'} {a.followUpDate}
                  </span>
                </span>
              </Link>
            ))}
          </div>
        )}
      </div>
    </div>
  );
};
