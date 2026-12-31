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
const data = { users: [], confirmTask: vi.fn(async () => {}), upsertTask: vi.fn(async () => {}), bulkUpdateTasks: vi.fn(async () => {}), tasks: [task('late', 'In Progress', '2020-01-01'), task('done', 'Completed', '2020-01-01'), task('future', 'New', '2099-01-01')] };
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

  it('opens on unfinished tasks, with the finished ones a filter away', () => {
    const names = () => [...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
    expect(names()).toEqual(['late', 'future']);
    act(() => chooseOption(container.querySelector('input[aria-label="Filter by task status"]')!, 'All'));
    expect(names()).toHaveLength(3);
  });

  it('links each task to its project and flags overdue ones', () => {
    act(() => chooseOption(container.querySelector('input[aria-label="Filter by task status"]')!, 'All'));
    expect(container.querySelectorAll('a[href="/consultancy/p1?tab=tasks"]')).toHaveLength(3);
    expect(container.querySelectorAll('.badge-red')).toHaveLength(1);
    expect(container.textContent).toContain('1 overdue');
  });

  it('gives a task with no project (a playbook task) no empty link', () => {
    const all = data.tasks;
    data.tasks = [{ ...task('call', 'New', ''), projectId: '', projectName: '' }];
    act(() => root.render(<ToastProvider key="playbook"><MemoryRouter><TasksPage /></MemoryRouter></ToastProvider>));
    data.tasks = all;
    expect(container.querySelectorAll('tbody a')).toHaveLength(0);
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

  it('changes the ticked tasks after one confirm that shows the count', async () => {
    const box = (label: string) => container.querySelector(`input[aria-label="${label}"]`) as HTMLInputElement;
    act(() => box('Select late').click());
    act(() => box('Select future').click());
    await act(async () => chooseOption(box('Change status'), 'Completed'));
    expect(document.querySelector('[role="alertdialog"]')!.textContent).toContain('Change 2 tasks?');
    expect(data.bulkUpdateTasks).not.toHaveBeenCalled();
    await act(async () => (document.querySelector('[role="alertdialog"] .btn-primary') as HTMLButtonElement).click());
    expect(data.bulkUpdateTasks).toHaveBeenCalledWith(['late', 'future'], { status: 'Completed' });
    expect(container.textContent).toContain('2 tasks updated');
    expect(container.querySelector('.task-bulk-bar')).toBeNull();
  });

  it('saves a booked date on leaving the box, puts it back on Escape and shows a failure on the row', async () => {
    const input = container.querySelector('input[aria-label="Booked date of future"]') as HTMLInputElement;
    data.upsertTask.mockClear();
    input.value = '2030-05-05';
    act(() => void input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })));
    expect(input.value).toBe('2099-01-01');
    data.upsertTask.mockRejectedValueOnce(new Error('No room'));
    input.value = '2030-05-05';
    await act(async () => void input.dispatchEvent(new FocusEvent('focusout', { bubbles: true })));
    expect(data.upsertTask).toHaveBeenCalledWith(expect.objectContaining({ id: 'future', bookedDate: '2030-05-05' }));
    expect(input.closest('tr')!.querySelector('[role="alert"]')!.textContent).toBe('No room');
    expect(input.value).toBe('2099-01-01');
  });

  it('filters to overdue tasks', () => {
    const select = container.querySelector('input[aria-label="Filter by task status"]')!;
    act(() => chooseOption(select, 'Overdue'));
    const names = [...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
    expect(names).toEqual(['late']);
  });

  const rerender = (tasks: ConsultancyTask[], key: string) => {
    const all = data.tasks;
    data.tasks = tasks;
    act(() => root.render(<ToastProvider key={key}><MemoryRouter><TasksPage /></MemoryRouter></ToastProvider>));
    act(() => chooseOption(container.querySelector('input[aria-label="Filter by task status"]')!, 'All'));
    data.tasks = all;
  };

  it('keeps a project\'s undated tasks in their own order', () => {
    rerender([{ ...task('build', 'New', ''), sortOrder: 90 }, { ...task('sow', 'New', ''), sortOrder: 10 }, { ...task('setup', 'New', ''), sortOrder: 30 }], 'order');
    expect([...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent)).toEqual(['sow', 'setup', 'build']);
  });

  it('flags an out of date task and confirms it', async () => {
    rerender([{ ...task('old', 'New', ''), outOfDate: true }], 'flag');
    expect(container.textContent).toContain('May be out of date');
    await act(async () => (container.querySelector('button[aria-label="Still applies: old"]') as HTMLButtonElement).click());
    expect(data.confirmTask).toHaveBeenCalledWith('old');
  });

  it('will not book or complete a blocked task, and says why to everybody', () => {
    rerender([{ ...task('set', 'New', ''), blockedReason: 'The SOW is not signed.' }], 'blocked');
    const date = container.querySelector('input[aria-label="Booked date of set"]') as HTMLInputElement;
    const status = container.querySelector('input[aria-label="Status of set"]')!;
    expect(date.disabled).toBe(true);
    for (const el of [date, status]) expect(container.querySelector(`#${el.getAttribute('aria-describedby')}`)!.textContent).toBe('The SOW is not signed.');
    expect(status.closest('.combobox')!.querySelector('[data-value="Completed"]')!.getAttribute('aria-disabled')).toBe('true');
  });
});
