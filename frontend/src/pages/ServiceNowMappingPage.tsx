import React from 'react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { ServiceNowAccountMapping } from '../types';

const mappingColumns: TableColumn<ServiceNowAccountMapping>[] = [
  { key: 'snName', label: 'ServiceNow Account Name', value: (m) => m.serviceNowAccountName },
  { key: 'snId', label: 'ServiceNow ID', value: (m) => m.serviceNowId },
  { key: 'mapped', label: 'Mapped SAMSync Account', value: (m) => m.mappedAccountName ?? '' },
  { key: 'status', label: 'Status', value: (m) => m.status },
  { key: 'lastSeen', label: 'Last Seen', value: (m) => m.lastSeen, type: 'date' },
];

export const ServiceNowMappingPage: React.FC = () => {
  const { can } = useRole();
  const { mappings, accounts, updateMapping } = useSamSyncData();

  const table = useTableControls(mappings, mappingColumns);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>ServiceNow account mappings</h1>
          <p className="page-desc">
            Reconcile incoming ServiceNow customer identifiers to SAMSync accounts
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <SortFilterHead table={table} />
              <tbody>
                {table.rows.map((m) => (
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
