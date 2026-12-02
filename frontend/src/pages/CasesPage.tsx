import React, { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockCases } from '../data/mockData';
import { SupportCase } from '../types';

export const CasesPage: React.FC = () => {
  const { role } = useRole();
  const [cases, setCases] = useState<SupportCase[]>(mockCases);
  const [activeOnly, setActiveOnly] = useState(false);

  useEffect(() => {
    fetchWithFallback<SupportCase[]>('/cases', role, mockCases).then((r) => setCases(r.data));
  }, [role]);

  const filtered = cases.filter((c) => !activeOnly || c.isActive);

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Support Cases</h2>
          <p className="page-desc">
            Mirrors <code>oh_case</code> with corrected <code>isActive</code> boolean (fixing legacy Dataverse inverted <code>1=False, 0=True</code> labels). External ServiceNow sync is deferred.
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontWeight: 600 }}>
              <input
                type="checkbox"
                checked={activeOnly}
                onChange={(e) => setActiveOnly(e.target.checked)}
              />
              Show Active Cases Only
            </label>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              {filtered.length} case(s)
            </span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Case #</th>
                  <th>Account</th>
                  <th>Short Description</th>
                  <th>Priority</th>
                  <th>Assigned To</th>
                  <th>State</th>
                  <th>Active</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((c) => (
                  <tr key={c.id}>
                    <td style={{ fontWeight: 600, color: 'var(--navy)' }}>{c.caseNumber}</td>
                    <td>{c.accountName}</td>
                    <td>{c.shortDescription}</td>
                    <td>
                      <span className={`badge ${c.priority === 'P1' ? 'badge-red' : 'badge-amber'}`}>
                        {c.priority}
                      </span>
                    </td>
                    <td>{c.assignedUser}</td>
                    <td>{c.state}</td>
                    <td>
                      <span className={`badge ${c.isActive ? 'badge-green' : 'badge-gray'}`}>
                        {c.isActive ? 'Active' : 'Closed'}
                      </span>
                    </td>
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
