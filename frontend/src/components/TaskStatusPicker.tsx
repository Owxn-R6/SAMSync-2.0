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

/** A task's status, saved as soon as it is picked. */
export const TaskStatusPicker: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error } = useTaskSave();

  return (
    <>
      <Combobox aria-label={`Status of ${task.taskName}`}
        className="select"
        disabled={disabled}
        value={task.status}
        onChange={(e) => void saveTask({ ...task, status: e.target.value as ConsultancyTask['status'] })}
      >
        <option value="New">New</option>
        <option value="In Progress">In Progress</option>
        <option value="Completed">Completed</option>
      </Combobox>
      {error}
    </>
  );
};

export const TaskAssigneePicker: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { saveTask, disabled, error } = useTaskSave();

  return (
    <>
      <PersonPicker kind="tasks" ariaLabel={`Assigned to for ${task.taskName}`}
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
        disabled={disabled}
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
