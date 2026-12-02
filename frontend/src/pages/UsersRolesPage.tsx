import React, { useEffect, useState } from 'react';
import { Check, Minus } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { PermissionAction, useRole } from '../auth/RoleContext';
import { mockUsers } from '../data/mockData';
import { AppUser, RoleName } from '../types';

const ALL_ROLES: RoleName[] = ['Admin', 'Consultant', 'Support', 'CJT', 'ReadOnly'];

const PERMISSION_LABELS: { action: PermissionAction; label: string }[] = [
  { action: 'accounts:write', label: 'Create / Edit Accounts' },
  { action: 'consultancy:write', label: 'Create / Edit Consultancy Projects' },
  { action: 'consultancy:finance', label: 'View Revenue / Gross Profit / Invoicing' },
  { action: 'documents:write', label: 'Edit Document Sections & Templates' },
  { action: 'cases:write', label: 'Manage Support Cases' },
  { action: 'mappings:write', label: 'Reconcile ServiceNow Mappings' },
  { action: 'bugs:write', label: 'Log Bugs & Feature Requests' },
  { action: 'reporting:export', label: 'Export Reporting CSVs' },
  { action: 'pages:edit', label: 'Edit Pages In-Browser (Page Studio)' },
  { action: 'users:manage', label: 'Manage System Users & RBAC Roles' },
];

export const UsersRolesPage: React.FC = () => {
  const { role, roleMatrix } = useRole();
  const [users, setUsers] = useState<AppUser[]>(mockUsers);

  useEffect(() => {
    fetchWithFallback<AppUser[]>('/users', role, mockUsers).then((r) => setUsers(r.data));
  }, [role]);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>System Users &amp; Access Matrix</h1>
          <p className="page-desc">
            Least-privilege role assignments and capability matrix for Softcat SAM internal users (20&ndash;40 user scope).
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>Internal Users ({users.length})</h3>
        </div>
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Full Name</th>
                  <th>Email</th>
                  <th>Assigned Role</th>
                  <th>ServiceNow ID</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {users.map((u) => (
                  <tr key={u.id}>
                    <td style={{ fontWeight: 600 }}>{u.fullName}</td>
                    <td>{u.email}</td>
                    <td>
                      <span className="badge badge-blue">{u.role}</span>
                    </td>
                    <td>{u.serviceNowId ?? '—'}</td>
                    <td>
                      <span className={`badge ${u.isActive ? 'badge-green' : 'badge-gray'}`}>
                        {u.isActive ? 'Active' : 'Inactive'}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>5-Role Permission Matrix (Active Role Highlighted: {role})</h3>
        </div>
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Capability</th>
                  {ALL_ROLES.map((r) => (
                    <th key={r} className={r === role ? 'col-active' : undefined}>
                      {r}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {PERMISSION_LABELS.map((p) => (
                  <tr key={p.action}>
                    <td style={{ fontWeight: 600 }}>{p.label}</td>
                    {ALL_ROLES.map((r) => {
                      const allowed = roleMatrix[r].includes(p.action);
                      return (
                        <td key={r} className={r === role ? 'col-active' : undefined}>
                          {allowed ? (
                            <Check size={16} color="var(--green-fg)" aria-hidden="true" />
                          ) : (
                            <Minus size={16} color="var(--muted)" aria-hidden="true" />
                          )}
                          <span className="sr-only">{allowed ? 'Allowed' : 'Not allowed'}</span>
                        </td>
                      );
                    })}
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
