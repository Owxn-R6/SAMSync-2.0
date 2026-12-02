import React, { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockAccounts, mockMappings } from '../data/mockData';
import { ServiceNowAccountMapping } from '../types';

export const ServiceNowMappingPage: React.FC = () => {
  const { role, can } = useRole();
  const [mappings, setMappings] = useState<ServiceNowAccountMapping[]>(mockMappings);

  useEffect(() => {
    fetchWithFallback<ServiceNowAccountMapping[]>('/mappings', role, mockMappings).then((r) =>
      setMappings(r.data)
    );
  }, [role]);

  const handleAssign = (mappingId: string, accountId: string) => {
    if (!can('mappings:write')) return;
    const acc = mockAccounts.find((a) => a.id === accountId);
    setMappings((prev) =>
      prev.map((m) =>
        m.id === mappingId
          ? {
              ...m,
              mappedAccountId: acc?.id,
              mappedAccountName: acc?.name,
              status: acc ? 'Mapped' : 'Pending',
            }
          : m
      )
    );
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>ServiceNow Account Mappings</h2>
          <p className="page-desc">
            Mirrors <code>oh_servicenowaccountmapping</code> reconciliation queue. Live ServiceNow API connector integration is deferred until core frame sign-off.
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
                        onChange={(e) => handleAssign(m.id, e.target.value)}
                      >
                        <option value="">-- Select Account --</option>
                        {mockAccounts.map((a) => (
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
