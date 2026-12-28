import React from 'react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { ConsultancyTask } from '../types';
import { Combobox } from './Combobox';

/** A task's status, saved as soon as it is picked. Used by the project's Tasks tab and the Tasks page. */
export const TaskStatusPicker: React.FC<{ task: ConsultancyTask }> = ({ task }) => {
  const { upsertTask } = useSamSyncData();
  const { can } = useRole();
  const { showToast } = useToast();

  return (
    <Combobox aria-label={`Status of ${task.taskName}`}
      className="select"
      disabled={!can('tasks:write')}
      value={task.status}
      onChange={(e) =>
        void upsertTask({ ...task, status: e.target.value as ConsultancyTask['status'] }).catch((err: unknown) =>
          showToast(err instanceof Error ? err.message : 'Failed to save task.', 'error')
        )
      }
    >
      <option value="New">New</option>
      <option value="In Progress">In Progress</option>
      <option value="Completed">Completed</option>
    </Combobox>
  );
};
