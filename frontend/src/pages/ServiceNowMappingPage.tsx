import React from 'react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const ServiceNowMappingPage: React.FC = () => {
  const { can } = useRole();
  const { mappings, accounts, updateMapping } = useSamSyncData();

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>ServiceNow Account Mappings</h2>
          <p className="page-desc">
            Mirrors <code>oh_servicenowaccountmapping</code> reconciliation queue. Live ServiceNow API sync is deferred.
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>ServiceNow Account Name</th>
                  <th>ServiceNow ID</th>
                  <th>Mapped SAMSync Account</th>
                  <th>Status</th>
                  <th>Last Seen</th>
                </tr>
              </thead>
              <tbody>
                {mappings.map((m) => (
                  <tr key={m.id}>
                    <td style={{ fontWeight: 600 }}>{m.serviceNowAccountName}</td>
                    <td>
                      <code>{m.serviceNowId}</code>
                    </td>
                    <td>
                      <select
                        className="select"
                        disabled={!can('mappings:write')}
                        value={m.mappedAccountId ?? ''}
                        onChange={(e) => updateMapping(m.id, e.target.value)}
                      >
                        <option value="">-- Select Account --</option>
                        {accounts.map((a) => (
                          <option key={a.id} value={a.id}>
                            {a.name}
                          </option>
                        ))}
                      </select>
                    </td>
                    <td>
                      <span
                        className={`badge ${
                          m.status === 'Mapped'
                            ? 'badge-green'
                            : m.status === 'Pending'
                            ? 'badge-amber'
                            : 'badge-gray'
                        }`}
                      >
                        {m.status}
                      </span>
                    </td>
                    <td>{m.lastSeen}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
};
