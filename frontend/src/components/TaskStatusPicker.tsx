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

const takenId = (task: ConsultancyTask) => `taken-${task.id}`;
const NEEDS_TIME = 'Enter the time taken before completing this task.';
/** The box's text as hours: null when empty, undefined when it can't be saved. */
const hoursIn = (box: HTMLInputElement) => {
  const text = box.value;
  if (box.validity.badInput) return undefined;
  if (text === '') return null;
  return /^\d{1,4}(\.\d{1,2})?$/.test(text) && Number(text) <= 1000 ? Number(text) : undefined;
};

/** How long the task really took. Saved on Enter or leaving the box. Nothing on a server that doesn't keep it yet. */
export const TaskTimeTaken: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error, setError } = useTaskSave();
  const [, setResets] = useState(0);
  if (task.actualHours === undefined) return <>—</>;
  const before = task.actualHours === null ? '' : String(task.actualHours);

  const commit = async (input: HTMLInputElement) => {
    const hours = hoursIn(input);
    if (hours === undefined) setError('Hours must be from 0 to 1000.');
    else if (hours === task.actualHours) return;
    else if (await saveTask({ ...task, actualHours: hours })) return;
    input.value = before;
    setResets((n) => n + 1);
  };

  return (
    <>
      <input id={takenId(task)} aria-label={`Time taken on ${task.taskName}, in hours`}
        key={before}
        className="input"
        style={{ width: 80 }}
        type="number"
        min={0}
        max={1000}
        step="any"
        disabled={disabled}
        defaultValue={before}
        onBlur={(e) => void commit(e.currentTarget)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') e.currentTarget.blur();
        }}
      />
      {error}
    </>
  );
};

/** A task's status, saved as soon as it is picked. */
export const TaskStatusPicker: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error, setError } = useTaskSave();

  const pick = (status: ConsultancyTask['status']) => {
    const next = { ...task, status };
    // Playbook tasks (no project) don't need a time
    if (status === 'Completed' && task.projectId && task.actualHours !== undefined) {
      // Read the box, not the saved task: what was just typed may still be on its way
      const box = document.getElementById(takenId(task)) as HTMLInputElement | null;
      const typed = box ? hoursIn(box) : task.actualHours;
      if (typed === null || typed === undefined) {
        box?.focus();
        return setError(NEEDS_TIME);
      }
      next.actualHours = typed;
    }
    void saveTask(next);
  };

  return (
    <>
      <Combobox aria-label={`Status of ${task.taskName}`}
        className="select"
        aria-describedby={task.blockedReason ? `blocked-${task.id}` : undefined}
        disabled={disabled}
        value={task.status}
        onChange={(e) => pick(e.target.value as ConsultancyTask['status'])}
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
