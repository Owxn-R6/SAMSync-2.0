import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ConsultancyTask } from '../types';
import { chooseOption } from '../components/chooseOption';
import { ToastProvider } from '../context/ToastProvider';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const task = (id: string, status: ConsultancyTask['status'], bookedDate: string) =>
  ({ id, projectId: 'p1', projectName: 'Upgrade', taskName: id, status, bookedDate, estimatedHours: 1, assignedTo: 'Sam' }) as ConsultancyTask;
const data = { upsertTask: vi.fn(async () => {}), tasks: [task('late', 'In Progress', '2020-01-01'), task('done', 'Completed', '2020-01-01'), task('future', 'New', '2099-01-01')] };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
// The Mine filter and saved views (#175) need the signed-in person
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Sam', isAuthenticatedMode: false }),
}));

const { isTaskOverdue } = await import('../data/isTaskOverdue');
const { TasksPage } = await import('./TasksPage');

describe('isTaskOverdue', () => {
  it('is an open task past its booked date', () => {
    expect(isTaskOverdue(task('a', 'New', '2026-12-21'), '2026-12-22')).toBe(true);
    expect(isTaskOverdue(task('a', 'New', '2026-12-22'), '2026-12-22')).toBe(false);
    expect(isTaskOverdue(task('a', 'Completed', '2020-01-01'), '2026-12-22')).toBe(false);
    expect(isTaskOverdue(task('a', 'New', ''), '2026-12-22')).toBe(false);
  });
});

describe('TasksPage', () => {
  let container: HTMLDivElement;
  let root: Root;
  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
    act(() => root.render(<ToastProvider><MemoryRouter><TasksPage /></MemoryRouter></ToastProvider>));
  });
  afterEach(() => act(() => root.unmount()));

  it('links each task to its project and flags overdue ones', () => {
    expect(container.querySelectorAll('a[href="/consultancy/p1?tab=tasks"]')).toHaveLength(3);
    expect(container.querySelectorAll('.badge-red')).toHaveLength(1);
    expect(container.textContent).toContain('1 overdue');
  });

  it('says when there are no tasks, instead of an empty table', () => {
    const all = data.tasks;
    data.tasks = [];
    act(() => root.render(<ToastProvider key="empty"><MemoryRouter><TasksPage /></MemoryRouter></ToastProvider>));
    data.tasks = all;
    expect(container.querySelector('.empty-state')!.textContent).toContain('No consultancy tasks yet.');
    expect(container.querySelector('table')).toBeNull();
  });

  it('lists soonest due first and undated last, also after the sort is cleared', () => {
    const all = data.tasks;
    data.tasks = [task('undated', 'New', ''), task('future', 'New', '2099-01-01'), task('late', 'New', '2020-01-01')];
    act(() => root.render(<ToastProvider key="sort"><MemoryRouter><TasksPage /></MemoryRouter></ToastProvider>));
    const names = () => [...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
    expect(names()).toEqual(['late', 'future', 'undated']);
    const heading = () => [...container.querySelectorAll('thead button')].find((b) => b.textContent!.includes('Booked Date')) as HTMLButtonElement;
    act(() => heading().click());
    expect(names()).toEqual(['future', 'late', 'undated']);
    act(() => heading().click());
    expect(names()).toEqual(['late', 'future', 'undated']);
    data.tasks = all;
  });

  it('saves a status picked in the list', async () => {
    const select = container.querySelector('input[aria-label="Status of future"]')!;
    await act(async () => chooseOption(select, 'Completed'));
    expect(data.upsertTask).toHaveBeenCalledWith(expect.objectContaining({ id: 'future', status: 'Completed' }));
  });

  it('filters to overdue tasks', () => {
    const select = container.querySelector('input[aria-label="Filter by task status"]')!;
    act(() => chooseOption(select, 'Overdue'));
    const names = [...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
    expect(names).toEqual(['late']);
  });
});
