import React, { useState } from 'react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { ConsultancyTask } from '../types';
import { Combobox } from './Combobox';
import { PersonPicker } from './PersonPicker';
import { useRowSave } from './useRowSave';

// A task's fields edited in a list row, each saved on its own. Used by the project's Tasks tab and the Tasks page.

function useTaskSave() {
  const { upsertTask } = useSamSyncData();
  const { can } = useRole();
  const row = useRowSave();
  return { ...row, disabled: !can('tasks:write'), saveTask: (task: ConsultancyTask) => row.save(() => upsertTask(task)) };
}

/** Under a task's name: whether a new SOW version left it behind, and why it can't be booked or completed. */
export const TaskFlags: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { confirmTask } = useSamSyncData();
  const { can } = useRole();
  const { save, error } = useRowSave();

  const confirm = async (button: HTMLButtonElement) => {
    const row = button.closest('tr');
    // The button goes with the flag, so focus moves to the row's status
    if (await save(() => confirmTask(task.id))) row?.querySelector<HTMLInputElement>('[aria-label^="Status of"]')?.focus();
  };

  return (
    <>
      {task.outOfDate && (
        <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginTop: 4 }}>
          <span className="badge badge-amber">May be out of date</span>
          {can('tasks:write') && (
            <button type="button" className="btn" aria-label={`Still applies: ${task.taskName}`} onClick={(e) => void confirm(e.currentTarget)}>
              Still applies
            </button>
          )}
        </div>
      )}
      {task.blockedReason && (
        <div id={`blocked-${task.id}`} style={{ fontWeight: 400, fontSize: 12, color: 'var(--muted)', marginTop: 4 }}>{task.blockedReason}</div>
      )}
      {error}
    </>
  );
};

/** A task's status, saved as soon as it is picked. */
export const TaskStatusPicker: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error } = useTaskSave();

  return (
    <>
      <Combobox aria-label={`Status of ${task.taskName}`}
        className="select"
        aria-describedby={task.blockedReason ? `blocked-${task.id}` : undefined}
        disabled={disabled}
        value={task.status}
        onChange={(e) => void saveTask({ ...task, status: e.target.value as ConsultancyTask['status'] })}
      >
        <option value="New">New</option>
        <option value="In Progress">In Progress</option>
        <option value="Completed" disabled={!!task.blockedReason}>Completed</option>
      </Combobox>
      {error}
    </>
  );
};

export const TaskAssigneePicker: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error } = useTaskSave();

  return (
    <>
      <PersonPicker kind={task.projectId ? 'projectTasks' : 'tasks'} ariaLabel={`Assigned to for ${task.taskName}`}
        disabled={disabled}
        userId={task.assignedUserId}
        name={task.assignedTo}
        onChange={(assignedUserId, assignedTo) => void saveTask({ ...task, assignedUserId, assignedTo })}
      />
      {error}
    </>
  );
};

/** Saved on Enter or leaving the box, not on each key; Escape puts the saved date back. */
export const TaskBookedDate: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error, setError } = useTaskSave();
  const [, setResets] = useState(0);

  const commit = async (input: HTMLInputElement) => {
    const text = input.value;
    // badInput: a half-typed date reads as '', which must not clear the saved one
    const bad = input.validity.badInput || (text !== '' && !/^20\d\d-/.test(text));
    if (bad) setError('Enter a full date from 2000 to 2099.');
    else if (text === task.bookedDate) return;
    else if (await saveTask({ ...task, bookedDate: text })) return;
    input.value = task.bookedDate;
    setResets((n) => n + 1);
  };

  return (
    <>
      <input aria-label={`Booked date of ${task.taskName}`}
        key={task.bookedDate}
        className="input"
        type="date"
        min="2000-01-01"
        max="2099-12-31"
        aria-describedby={task.blockedReason ? `blocked-${task.id}` : undefined}
        disabled={disabled || !!task.blockedReason}
        defaultValue={task.bookedDate}
        onBlur={(e) => void commit(e.currentTarget)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') e.currentTarget.blur();
          else if (e.key === 'Escape') {
            e.currentTarget.value = task.bookedDate;
            setError('');
          }
        }}
      />
      {error}
    </>
  );
};
