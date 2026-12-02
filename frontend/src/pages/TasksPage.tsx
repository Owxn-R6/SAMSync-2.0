import React, { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockTasks } from '../data/mockData';
import { ConsultancyTask } from '../types';

export const TasksPage: React.FC = () => {
  const { role } = useRole();
  const [tasks, setTasks] = useState<ConsultancyTask[]>(mockTasks);
  const [statusFilter, setStatusFilter] = useState('All');

  useEffect(() => {
    fetchWithFallback<ConsultancyTask[]>('/tasks', role, mockTasks).then((r) => setTasks(r.data));
  }, [role]);

  const filtered = tasks.filter((t) => statusFilter === 'All' || t.status === statusFilter);

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Consultancy Tasks</h2>
          <p className="page-desc">
            Mirrors <code>oh_consultancyprojecttasks</code>. Ensures task status is always required (fixing the blank status bug in legacy flows).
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
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              {filtered.length} task(s)
            </span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Task Name</th>
                  <th>Project</th>
                  <th>Assigned To</th>
                  <th>Booked Date</th>
                  <th>Est. Hours</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((t) => (
                  <tr key={t.id}>
                    <td style={{ fontWeight: 600 }}>{t.taskName}</td>
                    <td>{t.projectName}</td>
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
