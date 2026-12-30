/** Issue #547: a task list Admins keep in the admin console (GET /api/consultancy/templates). */
export interface ProjectTemplate {
  id: string;
  name: string;
  tasks: { name: string; estimatedHours: number; dueDays: number }[];
}
