import React from 'react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { NEW_ACCOUNT_FROM_MAPPING, ServiceNowAccountMapping } from '../types';
import { Combobox } from '../components/Combobox';
import { MineToggle } from '../components/MineToggle';
import { useListState } from '../hooks/useListState';
import { confirmDialog } from '../components/confirmDialog';
import { formatDate } from '../utils/localDate';

const mappingColumns: TableColumn<ServiceNowAccountMapping>[] = [
  { key: 'snName', label: 'ServiceNow Account Name', value: (m) => m.serviceNowAccountName },
  { key: 'snId', label: 'ServiceNow Account Number', value: (m) => m.serviceNowId },
  { key: 'mapped', label: 'Mapped Sync Customer', value: (m) => m.mappedAccountName ?? '' },
  { key: 'status', label: 'Status', value: (m) => m.status },
  { key: 'lastSeen', label: 'Last Seen', value: (m) => m.lastSeen, type: 'date' },
];

export const ServiceNowMappingPage: React.FC = () => {
  const { can } = useRole();
  const { mappings, accounts, updateMapping } = useSamSyncData();
  const { showToast } = useToast();

  const [showMapped, setShowMapped] = useListState('mappings.showMapped', false);
  const mappedCount = mappings.filter((m) => m.status === 'Mapped').length;
  const table = useTableControls(showMapped ? mappings : mappings.filter((m) => m.status !== 'Mapped'), mappingColumns);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>ServiceNow account mappings</h1>
          <p className="page-desc">
            ServiceNow never creates customers. Map each new ServiceNow account to an existing customer, or create a new one from it.
          </p>
        </div>
        <MineToggle id="show-mapped" label={`Show mapped (${mappedCount})`} checked={showMapped} onChange={setShowMapped} />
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
                      <Combobox
                        className="select"
                        aria-label={`Sync customer for ${m.serviceNowAccountName}`}
                        disabled={!can('mappings:write')}
                        value={m.mappedAccountId ?? ''}
                        onChange={async (e) => {
                          const value = e.target.value;
                          if (
                            value === NEW_ACCOUNT_FROM_MAPPING &&
                            !(await confirmDialog({ title: 'Create customer?', message: `A new Sync customer called "${m.serviceNowAccountName}" will be created and mapped. You can't undo this from here.`, confirmLabel: 'Create customer' }))
                          ) {
                            return;
                          }
                          try {
                            await updateMapping(m.id, value);
                            if (value) showToast(`${m.serviceNowAccountName} mapped.`, 'success');
                          } catch (err) {
                            showToast(err instanceof Error ? err.message : 'Failed to save mapping.', 'error');
                          }
                        }}
                      >
                        <option value="">-- Select Customer --</option>
                        {!m.mappedAccountId && (
                          <option value={NEW_ACCOUNT_FROM_MAPPING}>+ Create new customer from ServiceNow</option>
                        )}
                        {accounts.map((a) => (
                          <option key={a.id} value={a.id}>
                            {a.name}
                          </option>
                        ))}
                      </Combobox>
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
                    <td>{formatDate(m.lastSeen)}</td>
                  </tr>
                ))}
                {table.rows.length === 0 && (
                  <tr>
                    <td colSpan={mappingColumns.length} className="muted">
                      {table.isFiltered ? 'No accounts match your filters.' : 'No accounts waiting to be mapped.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
};
