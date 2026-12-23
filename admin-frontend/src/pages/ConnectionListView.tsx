import React from 'react';
import { Link } from 'react-router-dom';
import { PlatformConnection } from '../types';
import { ConnectionsView, groupByArea } from './connectionAreas';
import { LoadState } from './VendorCards';
import { connectionState, STATE_TEXT } from './vendors';

export const ViewSwitch: React.FC<{ view: ConnectionsView; onChange: (v: ConnectionsView) => void }> = ({ view, onChange }) => (
  <div className="tabs view-switch" role="group" aria-label="View">
    {(
      [
        ['category', 'By category'],
        ['list', 'List'],
      ] as const
    ).map(([v, label]) => (
      <button key={v} type="button" className={`tab-btn ${view === v ? 'active' : ''}`} aria-pressed={view === v} onClick={() => onChange(v)}>
        {label}
      </button>
    ))}
  </div>
);

export const ConnectionListView: React.FC<{ connections: PlatformConnection[]; state: LoadState }> = ({ connections, state }) => {
  if (state !== 'ready' || connections.length === 0) {
    return (
      <p className="conn-empty">
        {state === 'loading' ? 'Loading…' : state === 'failed' ? "The connections didn't load. Use Refresh to try again." : 'No connections yet.'}
      </p>
    );
  }
  return (
    <div className="card">
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Connection</th>
              <th>Customer</th>
              <th>Status</th>
            </tr>
          </thead>
          <tbody>
            {groupByArea(connections, (c) => c).map(([area, list]) => (
              <React.Fragment key={area.key}>
                <tr className="group-row">
                  <th colSpan={3} scope="colgroup">
                    <Link to={area.link}>{area.name}</Link> <small>({list.length})</small>
                  </th>
                </tr>
                {list.map((c) => {
                  const [text, pill] = STATE_TEXT[connectionState(c)];
                  return (
                    <tr key={c.id}>
                      <td>
                        <strong>{c.displayName}</strong>
                        <div className="conn-sub">{c.baseUrl}</div>
                      </td>
                      <td>{c.accountName || 'Shared'}</td>
                      <td>
                        <span className={`pill ${pill}`}>{text}</span>
                      </td>
                    </tr>
                  );
                })}
              </React.Fragment>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
};
