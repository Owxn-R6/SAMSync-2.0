import React, { useEffect, useState } from 'react';
import { Link, Navigate } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { DataQualityReport } from '../types';

export const DataQualityPage: React.FC = () => {
  const { role, can } = useRole();
  const allowed = can('dataquality:read');
  const [report, setReport] = useState<DataQualityReport | null>(null);
  const [error, setError] = useState('');

  const reconnects = useReconnectCount();
  useEffect(() => {
    if (!allowed) return;
    let cancelled = false;
    apiJson<DataQualityReport>('/data-quality', role)
      .then((r) => {
        if (cancelled) return;
        setReport(r);
        setError('');
      })
      .catch((e) => !cancelled && setError(e instanceof Error ? e.message : 'Unknown error'));
    return () => {
      cancelled = true;
    };
  }, [allowed, role, reconnects]);

  if (!allowed) return <Navigate to="/" replace />;

  const clean = report?.checks.filter((check) => check.count === 0) ?? [];

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Data quality</h1>
          <p className="page-desc">
            Gaps in customer data that make reports and early warnings wrong.
            {report && ` ${report.total} issue${report.total === 1 ? '' : 's'} found.`}
          </p>
        </div>
      </div>

      {error && (
        <div className="empty-state" role="alert">
          <p>Couldn&apos;t load the data quality checks: {error}</p>
        </div>
      )}
      {!report && !error && (
        <p role="status" className="page-desc">
          Checking the data...
        </p>
      )}

      {report?.checks.filter((check) => check.count > 0).map((check) => (
        <div key={check.key} className="card">
          <div className="card-body">
            <details>
              <summary style={{ cursor: 'pointer', fontWeight: 600 }}>
                {check.label} <span className="badge badge-amber">{check.count}</span>
              </summary>
              <p className="page-desc">How to fix: {check.fix}</p>
              <div className="table-wrap">
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Record</th>
                      <th>Fix</th>
                    </tr>
                  </thead>
                  <tbody>
                    {check.items.map((item) => (
                      <tr key={item.id}>
                        <td>{item.name}</td>
                        <td>
                          <Link className="table-link" to={item.link} aria-label={`Open ${item.name}`}>
                            Open
                          </Link>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </details>
          </div>
        </div>
      ))}

      {clean.length > 0 && (
        <div className="card">
          <div className="card-body">
            <details>
              <summary style={{ cursor: 'pointer', color: 'var(--muted)' }}>No issues ({clean.length})</summary>
              <ul>
                {clean.map((check) => (
                  <li key={check.key}>{check.label}</li>
                ))}
              </ul>
            </details>
          </div>
        </div>
      )}
    </div>
  );
};
