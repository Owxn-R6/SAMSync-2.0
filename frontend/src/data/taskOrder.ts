import { ConsultancyTask } from '../types';

/** Each project's tasks in their sortOrder, then as received; projects stay in the order they first appear. */
export function inTaskOrder(tasks: readonly ConsultancyTask[]): ConsultancyTask[] {
  const first = new Map<string, number>();
  tasks.forEach((t, i) => first.has(t.projectId) || first.set(t.projectId, i));
  return [...tasks].sort((a, b) => first.get(a.projectId)! - first.get(b.projectId)! || (a.sortOrder ?? 0) - (b.sortOrder ?? 0));
}
