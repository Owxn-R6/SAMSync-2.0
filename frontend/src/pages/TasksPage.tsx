import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const TasksPage: React.FC = () => {
  const { tasks } = useSamSyncData();
  const navigate = useNavigate();
  const [statusFilter, setStatusFilter] = useState('All');

  const filtered = tasks.filter((t) => statusFilter === 'All' || t.status === statusFilter);

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Consultancy Tasks</h2>
          <p className="page-desc">
            Mirrors <code>My Tasks</code> view. Click any task to open its parent Consultancy Project.
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <select
                className="select"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value)}
              >
                <option value="All">Status: All</option>
                <option value="New">New</option>
                <option value="In Progress">In Progress</option>
                <option value="Completed">Completed</option>
              </select>
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>{filtered.length} task(s)</span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Task Name</th>
                  <th>Consultancy Project</th>
                  <th>Assigned To</th>
                  <th>Booked Date</th>
                  <th>Est. Hours</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((t) => (
                  <tr
                    key={t.id}
                    className="clickable"
                    onClick={() => navigate(`/consultancy/${t.projectId}`)}
                  >
                    <td style={{ fontWeight: 600 }}>{t.taskName}</td>
                    <td style={{ color: 'var(--accent)', fontWeight: 600 }}>{t.projectName}</td>
                    <td>{t.assignedTo}</td>
                    <td>{t.bookedDate}</td>
                    <td>{t.estimatedHours}h</td>
                    <td>
                      <span
                        className={`badge ${
                          t.status === 'Completed'
                            ? 'badge-green'
                            : t.status === 'In Progress'
                            ? 'badge-blue'
                            : 'badge-amber'
                        }`}
                      >
                        {t.status}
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
