import type { ConsultancyTask } from '../types';

/** A task still open after its booked date. `today` is YYYY-MM-DD. */
export const isTaskOverdue = (t: ConsultancyTask, today: string): boolean =>
  t.status !== 'Completed' && !!t.bookedDate && t.bookedDate.slice(0, 10) < today;
