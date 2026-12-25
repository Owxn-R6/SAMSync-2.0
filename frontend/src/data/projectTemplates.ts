import { ConsultancyProject, ConsultancyTask } from '../types';
import { localDate } from '../utils/localDate';

/** Issue #547: a task list Admins keep in the admin console (GET /api/consultancy/templates). */
export interface ProjectTemplate {
  id: string;
  name: string;
  tasks: { name: string; estimatedHours: number; dueDays: number }[];
}

/** The template's tasks for a new project: each booked dueDays calendar days after the project's booked date, for its consultant. */
export function templateTasks(template: ProjectTemplate, project: ConsultancyProject): ConsultancyTask[] {
  const [y, m, d] = (project.bookedDate || localDate()).split('-').map(Number);
  return template.tasks.map((t, i) => ({
    id: `tsk-${Date.now()}-${i}`,
    projectId: project.id,
    projectName: project.projectName,
    taskName: t.name,
    status: 'New',
    estimatedHours: t.estimatedHours,
    bookedDate: localDate(new Date(y, m - 1, d + t.dueDays)),
    assignedTo: project.consultant,
    assignedUserId: project.consultantUserId,
  }));
}
