import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const CasesPage: React.FC = () => {
  const { cases } = useSamSyncData();
  const navigate = useNavigate();
  const [activeOnly, setActiveOnly] = useState(false);

  const filtered = cases.filter((c) => !activeOnly || c.isActive);

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Case View</h2>
          <p className="page-desc">
            Click any case to open its full-page detail form (fixes Dataverse inverted <code>oh_Active</code> labels).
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
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>{filtered.length} case(s)</span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Case Number</th>
                  <th>Customer</th>
                  <th>Contact</th>
                  <th>Short Description</th>
                  <th>Assigned User</th>
                  <th>State</th>
                  <th>Priority</th>
                  <th>Active</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((c) => (
                  <tr
                    key={c.id}
                    className="clickable"
                    onClick={() => navigate(`/cases/${c.id}`)}
                  >
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>{c.caseNumber}</td>
                    <td>{c.accountName}</td>
                    <td>{c.contactName}</td>
                    <td>{c.shortDescription}</td>
                    <td>{c.assignedUser}</td>
                    <td>{c.state}</td>
                    <td>
                      <span className={`badge ${c.priority === 'P1' ? 'badge-red' : 'badge-amber'}`}>
                        {c.priority}
                      </span>
                    </td>
                    <td>
                      <span className={`badge ${c.isActive ? 'badge-green' : 'badge-gray'}`}>
                        {c.isActive ? 'True' : 'False'}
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
