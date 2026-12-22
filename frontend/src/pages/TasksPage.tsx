import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { ConsultancyTask } from '../types';
import { SavedViews } from '../components/SavedViews';
import { MineToggle } from '../components/MineToggle';
import { isMyTask, useMe } from '../data/mine';

const taskColumns: TableColumn<ConsultancyTask>[] = [
  { key: 'task', label: 'Task Name', value: (t) => t.taskName },
  { key: 'project', label: 'Consultancy Project', value: (t) => t.projectName },
  { key: 'assigned', label: 'Assigned To', value: (t) => t.assignedTo },
  { key: 'booked', label: 'Booked Date', value: (t) => t.bookedDate, type: 'date' },
  { key: 'hours', label: 'Est. Hours', value: (t) => t.estimatedHours, type: 'number' },
  { key: 'status', label: 'Status', value: (t) => t.status },
];

export const TasksPage: React.FC = () => {
  const { tasks } = useSamSyncData();
  const navigate = useNavigate();
  const [statusFilter, setStatusFilter] = useState('All');

  const [mineOnly, setMineOnly] = useState(false);
  const me = useMe();

  const filtered = tasks.filter(
    (t) => (statusFilter === 'All' || t.status === statusFilter) && (!mineOnly || isMyTask(me, t))
  );

  const table = useTableControls(filtered, taskColumns);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Consultancy tasks</h1>
          <p className="page-desc">
            Click any task row to open its parent consultancy project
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
              <MineToggle id="my-tasks" label="Mine" checked={mineOnly} onChange={setMineOnly} />
              <SavedViews
                page="tasks"
                current={{ statusFilter, mineOnly, columns: table.filters, sort: table.sort }}
                onApply={(v) => {
                  setStatusFilter(v.statusFilter);
                  setMineOnly(v.mineOnly);
                  table.restore(v.columns, v.sort);
                }}
              />
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>{table.rows.length} task(s)</span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <SortFilterHead table={table} />
              <tbody>
                {table.rows.map((t) => (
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
