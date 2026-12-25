import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { OverduePlanEntry } from '../data/accountPlans';

/** Issue #179, Home card: the signed-in person's overdue QBRs and account plan reviews. Hidden when there are none. */
export const MyPlanReviews: React.FC = () => {
  const { role } = useRole();
  const [rows, setRows] = useState<OverduePlanEntry[]>([]);
  const [failed, setFailed] = useState(false);

  const reconnects = useReconnectCount();
  useEffect(() => {
    apiJson<OverduePlanEntry[]>('/account-plans/overdue?mine=true', role)
      .then((r) => {
        setRows(r);
        setFailed(false);
      })
      .catch(() => setFailed(true));
  }, [role, reconnects]);

  if (!failed && rows.length === 0) return null;

  return (
    <div className="card">
      <div className="card-header">
        <h2>My overdue QBRs and plan reviews</h2>
      </div>
      <div className="card-body">
        {failed ? (
          <p style={{ margin: 0 }}>Couldn&apos;t load your QBRs and plan reviews.</p>
        ) : (
          <div className="triage-list">
            {rows.map((r) => (
              <Link key={`${r.accountId}-${r.itemId ?? 'qbr'}`} to={`/accounts/${r.accountId}?tab=plan`} className="triage-item">
                <div>
                  <div className="triage-item-title">{r.accountName}</div>
                  <div className="triage-item-meta">{r.kind === 'QBR' ? 'QBR' : `${r.kind}: ${r.title}`}</div>
                </div>
                <span className="status-inline">
                  <span className="status-dot dot-red" aria-hidden="true" />
                  <span>Overdue {r.dueDate}</span>
                </span>
              </Link>
            ))}
          </div>
        )}
      </div>
    </div>
  );
};
