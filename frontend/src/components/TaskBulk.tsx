import { useState } from 'react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { ConsultancyTask } from '../types';
import { formatTableDate } from '../utils/tableControls';
import { Combobox } from './Combobox';
import { confirmDialog } from './confirmDialog';
import { PersonPicker } from './PersonPicker';

export type TaskChanges = Partial<Pick<ConsultancyTask, 'status' | 'assignedUserId' | 'bookedDate'>>;

interface Props {
  /** The rows the table shows now: a ticked row that a filter has since hidden is left alone. */
  shownIds: readonly string[];
  selected: ReadonlySet<string>;
  onSelect: (ids: Set<string>) => void;
}

export function TaskSelectAll({ shownIds, selected, onSelect }: Props) {
  const all = shownIds.length > 0 && shownIds.every((id) => selected.has(id));
  return (
    <label style={{ display: 'flex', gap: 6, alignItems: 'center', margin: '8px 0' }}>
      <input type="checkbox" checked={all} onChange={() => onSelect(all ? new Set() : new Set(shownIds))} />
      Select all on this page ({shownIds.length})
    </label>
  );
}

/** Issue #664: change every ticked task at once. Goes after the table, and sticks to the bottom of the screen. */
export function TaskBulkBar({ shownIds, selected, onSelect }: Props) {
  const { tasks, bulkUpdateTasks } = useSamSyncData();
  const { showToast } = useToast();
  const [date, setDate] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const ids = shownIds.filter((id) => selected.has(id));
  if (ids.length === 0) return null;
  const count = `${ids.length} ${ids.length === 1 ? 'task' : 'tasks'}`;

  const apply = async (what: string, changes: TaskChanges) => {
    const ok = await confirmDialog({
      title: `Change ${count}?`,
      message: `${what} on ${count}. If any task can't take the change, nothing is saved.`,
      confirmLabel: `Change ${count}`,
    });
    if (!ok) return;
    setBusy(true);
    setError('');
    try {
      await bulkUpdateTasks(ids, changes);
      showToast(`${count} updated`);
      onSelect(new Set());
      setDate('');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'The bulk update failed. Nothing was saved.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="task-bulk-bar" role="region" aria-label="Bulk actions">
      <strong>{ids.length} selected</strong>
      <Combobox aria-label="Change status" className="select" disabled={busy} value=""
        onChange={(e) => {
          const status = e.target.value as ConsultancyTask['status'];
          if (status) void apply(`Set status to ${status}`, { status });
        }}
      >
        <option value="">Change status</option>
        <option value="New">New</option>
        <option value="In Progress">In Progress</option>
        <option value="Completed">Completed</option>
      </Combobox>
      <PersonPicker kind={tasks.some((t) => t.projectId && ids.includes(t.id)) ? 'projectTasks' : 'tasks'} ariaLabel="Reassign" emptyLabel="Reassign to" disabled={busy}
        onChange={(assignedUserId, name) => {
          if (assignedUserId) void apply(`Reassign to ${name}`, { assignedUserId });
        }}
      />
      <input className="input" type="date" aria-label="New booked date" min="2000-01-01" max="2099-12-31" disabled={busy}
        style={{ width: 'auto' }} value={date} onChange={(e) => setDate(e.target.value)} />
      <button type="button" className="btn" disabled={busy || !/^20\d\d-/.test(date)}
        onClick={() => void apply(`Set the booked date to ${formatTableDate(date)}`, { bookedDate: date })}>
        Change booked date
      </button>
      <button type="button" className="btn" disabled={busy} onClick={() => { setError(''); onSelect(new Set()); }}>
        Clear selection
      </button>
      {error && (
        <div className="alert-error" role="alert" style={{ flexBasis: '100%', margin: 0 }}>
          {error}
        </div>
      )}
    </div>
  );
}
