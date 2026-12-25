import { describe, expect, it } from 'vitest';
import { ConsultancyProject } from '../types';
import { templateTasks } from './projectTemplates';

const project = { id: 'p1', projectName: 'Contoso Healthcheck', consultant: 'Sam Lee', consultantUserId: 'u1', bookedDate: '2026-12-30' } as ConsultancyProject;

describe('templateTasks', () => {
  it('books each task its due days after the project, for the project consultant', () => {
    const tasks = templateTasks(
      { id: 't', name: 'Healthcheck', tasks: [{ name: 'Kick-off', estimatedHours: 2, dueDays: 0 }, { name: 'Report', estimatedHours: 8, dueDays: 5 }] },
      project
    );
    expect(tasks.map((t) => [t.taskName, t.estimatedHours, t.bookedDate, t.projectId, t.assignedUserId, t.status])).toEqual([
      ['Kick-off', 2, '2026-12-30', 'p1', 'u1', 'New'],
      ['Report', 8, '2027-01-04', 'p1', 'u1', 'New'],
    ]);
    expect(new Set(tasks.map((t) => t.id)).size).toBe(2);
  });
});
