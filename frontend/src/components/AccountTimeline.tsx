import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { buildAccountTimeline, TIMELINE_TYPES, TimelineEntry, TimelineType } from '../data/accountTimeline';
import { AccountActivity, HotCustomerPeriod } from '../types';
import { formatTableDate } from '../utils/tableControls';
import { localDate } from '../utils/localDate';

export const TIMELINE_PAGE = 50;

interface Props {
  accountId: string;
  hotHistory: HotCustomerPeriod[];
  onOpenTab: (tab: 'renewals' | 'hot' | 'summary') => void;
}

const muted = { color: 'var(--muted)' } as const;

/** Everything that happened to one customer, newest first. */
export const AccountTimeline: React.FC<Props> = ({ accountId, hotHistory, onOpenTab }) => {
  const { cases, renewals, projects, documents, notes } = useSamSyncData();
  const { role } = useRole();
  const [activities, setActivities] = useState<AccountActivity[]>([]);
  const [activitiesFailed, setActivitiesFailed] = useState(false);
  const reconnects = useReconnectCount();
  useEffect(() => {
    apiJson<AccountActivity[]>(`/activities?accountId=${encodeURIComponent(accountId)}`, role)
      .then((rows) => {
        setActivities(rows);
        setActivitiesFailed(false);
      })
      .catch(() => setActivitiesFailed(true));
  }, [accountId, role, reconnects]);
  const [hidden, setHidden] = useState<TimelineType[]>([]);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [limit, setLimit] = useState(TIMELINE_PAGE);

  const entries = useMemo(
    () =>
      buildAccountTimeline(
        accountId,
        { cases, hotHistory, renewals, projects, documents, notes, activities },
        localDate(),
      ),
    [accountId, cases, hotHistory, renewals, projects, documents, notes, activities],
  );
  const matching = entries.filter((e) => {
    const day = e.date.slice(0, 10);
    return !hidden.includes(e.type) && (!from || day >= from) && (!to || day <= to);
  });

  const title = (e: TimelineEntry) => {
    const { link } = e;
    return 'to' in link ? (
      <Link className="table-link" to={link.to}>
        {e.title}
      </Link>
    ) : (
      <button type="button" className="table-link" style={{ background: 'none', border: 0, padding: 0, cursor: 'pointer' }} onClick={() => onOpenTab(link.tab)}>
        {e.title}
      </button>
    );
  };

  return (
    <div className="card">
      <div className="card-header">
        <h3>Timeline</h3>
      </div>
      <div className="card-body">
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center', marginBottom: 14 }}>
          {TIMELINE_TYPES.map((t) => {
            const on = !hidden.includes(t);
            return (
              <button
                key={t}
                type="button"
                className={`btn btn-sm ${on ? 'btn-primary' : ''}`}
                aria-pressed={on}
                onClick={() => {
                  setHidden(on ? [...hidden, t] : hidden.filter((h) => h !== t));
                  setLimit(TIMELINE_PAGE);
                }}
              >
                {t}
              </button>
            );
          })}
          {(
            [
              ['From', from, setFrom],
              ['To', to, setTo],
            ] as const
          ).map(([label, value, set]) => (
            <label key={label} style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
              {label}
              <input
                className="input"
                type="date"
                style={{ width: 'auto' }}
                value={value}
                onChange={(e) => {
                  set(e.target.value);
                  setLimit(TIMELINE_PAGE);
                }}
              />
            </label>
          ))}
        </div>
        {activitiesFailed && (
          <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
            Couldn't load activities.
          </div>
        )}
        {matching.length === 0 ? (
          <p className="page-desc">{entries.length === 0 ? 'Nothing recorded for this customer yet.' : 'Nothing matches these filters.'}</p>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Date</th>
                <th>Type</th>
                <th>What happened</th>
              </tr>
            </thead>
            <tbody>
              {matching.slice(0, limit).map((e) => (
                <tr key={e.key}>
                  <td style={{ whiteSpace: 'nowrap' }}>{formatTableDate(e.date.slice(0, 10))}</td>
                  <td>
                    <span className="badge badge-gray">{e.type}</span>
                  </td>
                  <td>
                    {title(e)}
                    <div style={{ ...muted, fontSize: 12.5, whiteSpace: 'pre-wrap' }}>{e.detail}</div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {matching.length > limit && (
          <button type="button" className="btn" style={{ marginTop: 12 }} onClick={() => setLimit(limit + TIMELINE_PAGE)}>
            Show more ({matching.length - limit} left)
          </button>
        )}
      </div>
    </div>
  );
};
