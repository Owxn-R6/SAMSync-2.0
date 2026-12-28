import React from 'react';
import { useListState } from '../hooks/useListState';
import { Link } from 'react-router-dom';
import { CheckSquare } from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { SortState, sortRows, TableColumn } from '../utils/tableControls';
import { ConsultancyTask } from '../types';
import { SavedViews } from '../components/SavedViews';
import { MineToggle } from '../components/MineToggle';
import { isMyTask, useMe } from '../data/mine';
import { localDate } from '../utils/localDate';
import { isTaskOverdue } from '../data/isTaskOverdue';
import { Combobox } from '../components/Combobox';

const taskColumns: TableColumn<ConsultancyTask>[] = [
  { key: 'task', label: 'Task Name', value: (t) => t.taskName },
  { key: 'project', label: 'Consultancy Project', value: (t) => t.projectName },
  { key: 'assigned', label: 'Assigned To', value: (t) => t.assignedTo },
  { key: 'booked', label: 'Booked Date', value: (t) => t.bookedDate, type: 'date' },
  { key: 'hours', label: 'Est. Hours', value: (t) => t.estimatedHours, type: 'number' },
  { key: 'status', label: 'Status', value: (t) => t.status },
];

// Soonest due first, tasks with no date last.
const byDueDate: SortState = { key: 'booked', direction: 'asc' };

export const TasksPage: React.FC = () => {
  const { tasks } = useSamSyncData();
  const [statusFilter, setStatusFilter] = useListState('tasks.statusFilter', 'All');
  const today = localDate();

  const [mineOnly, setMineOnly] = useListState('tasks.mineOnly', false);
  const me = useMe();

  const filtered = tasks.filter(
    (t) =>
      (statusFilter === 'All' ? true : statusFilter === 'Overdue' ? isTaskOverdue(t, today) : t.status === statusFilter) &&
      (!mineOnly || isMyTask(me, t))
  );
  const overdueCount = tasks.filter((t) => isTaskOverdue(t, today)).length;

  const table = useTableControls(
    // Pre-sorted too, so "no sort" (third heading click, older saved views) is still due-date order
    sortRows(filtered, taskColumns, byDueDate),
    taskColumns,
    byDueDate,
    'tasks'
  );

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Consultancy Tasks</h1>
          <p className="page-desc">
            Select a task to open its consultancy project
            {overdueCount > 0 && ` • ${overdueCount} overdue`}
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <Combobox
                className="select"
                aria-label="Filter by task status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value)}
              >
                <option value="All">Status: All</option>
                <option value="New">New</option>
                <option value="In Progress">In Progress</option>
                <option value="Completed">Completed</option>
                <option value="Overdue">Overdue</option>
              </Combobox>
              <FiltersToggle table={table} />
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

          {filtered.length === 0 ? (
            <div className="empty-state">
              <CheckSquare size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>{tasks.length === 0 ? 'No consultancy tasks yet.' : 'No tasks match your current filter.'}</p>
              {(statusFilter !== 'All' || mineOnly) && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setStatusFilter('All');
                    setMineOnly(false);
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <SortFilterHead table={table} />
                <tbody>
                  {table.rows.map((t) => (
                    <tr key={t.id}>
                      <td style={{ fontWeight: 600 }}>{t.taskName}</td>
                      <td>
                        <Link to={`/consultancy/${t.projectId}`} className="table-link">
                          {t.projectName}
                        </Link>
                      </td>
                      <td>{t.assignedTo}</td>
                      <td>
                        {t.bookedDate}
                        {isTaskOverdue(t, today) && (
                          <span className="badge badge-red" style={{ marginLeft: 6 }}>
                            Overdue
                          </span>
                        )}
                      </td>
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
          )}
        </div>
      </div>
    </div>
  );
};
