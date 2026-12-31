import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption, chosenValue } from '../components/chooseOption';
import { ToastProvider } from '../context/ToastProvider';
import type { ConsultancyProject, ConsultancyTask } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const project = (id: string, more: Partial<ConsultancyProject> = {}) => ({
  id, projectName: id, accountId: 'a1', accountName: 'Contoso', status: 'In Progress', workType: 'Implementation', consultant: 'Alex Reed', cjt: 'Cas Jay',
  estimatedHours: 10, orderReference: '', chargeable: false, revenue: 0, ...more,
}) as ConsultancyProject;
const task = (id: string, more: Partial<ConsultancyTask> = {}) =>
  ({ id, projectId: 'p1', projectName: 'p1', taskName: id, status: 'In Progress', estimatedHours: 2, actualHours: null, bookedDate: '', assignedTo: '', ...more }) as ConsultancyTask;

const data = {
  users: [], accounts: [], documents: [], notes: [], cases: [], allCasesLoaded: true,
  projects: [] as ConsultancyProject[], tasks: [] as ConsultancyTask[],
  upsertTask: vi.fn(async () => {}), bulkUpdateTasks: vi.fn(async () => {}), updateProject: vi.fn(), addNote: vi.fn(), deleteNote: vi.fn(),
  loadClosedCases: async () => {},
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Sam' }) }));
const confirm = vi.fn<(o: { message: string }) => Promise<boolean>>(async () => true);
vi.mock('../components/confirmDialog', () => ({ confirmDialog: (o: { message: string }) => confirm(o) }));

const { ConsultancyDetailPage } = await import('./ConsultancyDetailPage');
const { ConsultancyPage } = await import('./ConsultancyPage');
const { TasksPage } = await import('./TasksPage');

let container: HTMLDivElement;
let root: Root;
const Where = () => <output data-testid="search">{useLocation().search}</output>;
const show = (url: string) =>
  act(async () =>
    root.render(
      <ToastProvider key={url + Math.random()}>
        <MemoryRouter initialEntries={[url]}>
          <Where />
          <Routes>
            <Route path="/consultancy" element={<ConsultancyPage />} />
            <Route path="/consultancy/:id" element={<ConsultancyDetailPage />} />
            <Route path="/tasks" element={<TasksPage />} />
          </Routes>
        </MemoryRouter>
      </ToastProvider>
    )
  );
const byLabel = (label: string) => container.querySelector<HTMLInputElement>(`[aria-label="${label}"]`)!;
const taken = (name: string) => byLabel(`Time taken on ${name}, in hours`);
const type = (input: HTMLInputElement, value: string) =>
  act(() => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });

beforeEach(() => {
  data.projects = [project('p1')];
  data.tasks = [];
  data.upsertTask.mockClear();
  data.bulkUpdateTasks.mockClear();
  confirm.mockClear();
  container = document.createElement('div');
  document.body.appendChild(container);
  root = createRoot(container);
});
afterEach(() => {
  act(() => root.unmount());
  container.remove();
});

describe.each(['/consultancy/p1?tab=tasks', '/tasks'])('time taken on %s', (url) => {
  it('is needed to complete a task, and is sent with the status', async () => {
    data.tasks = [task('Audit')];
    await show(url);
    await act(async () => chooseOption(byLabel('Status of Audit'), 'Completed'));
    expect(data.upsertTask).not.toHaveBeenCalled();
    expect(document.activeElement).toBe(taken('Audit'));
    expect(container.querySelector('[role="alert"]')!.textContent).toBe('Enter the time taken before completing this task.');

    await type(taken('Audit'), '4');
    await act(async () => chooseOption(byLabel('Status of Audit'), 'Completed'));
    expect(data.upsertTask).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'Completed', actualHours: 4 }));
  });

  it('is saved on leaving the box, and not shown by a server without it', async () => {
    data.tasks = [task('Audit'), task('Old', { actualHours: undefined })];
    await show(url);
    expect(taken('Old')).toBeNull();
    await type(taken('Audit'), '2.25');
    expect(data.upsertTask).not.toHaveBeenCalled();
    await act(async () => taken('Audit').dispatchEvent(new FocusEvent('focusout', { bubbles: true })));
    expect(data.upsertTask).toHaveBeenLastCalledWith(expect.objectContaining({ id: 'Audit', actualHours: 2.25 }));
  });
});

describe('planned time', () => {
  it('is read-only when the server says it is fixed', async () => {
    data.tasks = [task('Fixed', { planFixed: true }), task('Open')];
    await show('/consultancy/p1?tab=tasks');
    expect(byLabel('Planned hours of Fixed')).toBeNull();
    expect(container.textContent).toContain('2 h');
    expect(byLabel('Planned hours of Open').value).toBe('2');
  });
});

describe('bulk complete', () => {
  it('leaves out tasks with no time taken, says which, and changes the rest', async () => {
    data.tasks = [task('Timed', { actualHours: 0 }), task('Untimed')];
    await show('/tasks');
    await act(async () => byLabel('Select Timed').click());
    await act(async () => byLabel('Select Untimed').click());
    await act(async () => chooseOption(byLabel('Change status'), 'Completed'));
    expect(confirm.mock.calls[0][0].message).toContain('Not completed, because no time taken is entered: Untimed.');
    expect(data.bulkUpdateTasks).toHaveBeenCalledWith(['Timed'], { status: 'Completed' });
    expect(byLabel('Select Untimed').checked).toBe(true);
    expect(byLabel('Select Timed').checked).toBe(false);
    expect(container.querySelector('[role="alert"]')!.textContent).toContain('Untimed');
  });
});

describe('project time summary', () => {
  const time = (state: NonNullable<ConsultancyProject['time']>['state'], used: number, forecast: number) =>
    ({ budget: 10, used, remaining: 10 - used, forecast, pace: 1, state });
  const summary = () => container.querySelector('[aria-label="Project time"]')?.textContent ?? null;

  it.each([
    ['', 0, 10, ''],
    ['OnTrack', 2, 10, ''],
    ['AtRisk', 6, 14, 'May run out of time: likely 14 h against 10 h planned.'],
    ['Over', 12, 14, 'Out of time: 12 h used against 10 h planned.'],
  ] as const)('in state "%s"', async (state, used, forecast, warning) => {
    data.projects = [project('p1', { time: time(state, used, forecast) })];
    await show('/consultancy/p1');
    expect(summary()).toContain('Planned: 10 h');
    expect(summary()).toContain(`Likely total: ${forecast} h`);
    expect(container.querySelector('.alert-error')?.textContent ?? '').toBe(warning);
  });

  it('shows nothing without time, and the budget is read-only on a SOW-led project', async () => {
    await show('/consultancy/p1');
    expect(summary()).toBeNull();
    data.projects = [project('p1', { sowRequired: true, time: { ...time('', 0, 0), budget: 0, remaining: 0 } })];
    await show('/consultancy/p1');
    expect(summary()).toBeNull();
    const total = container.querySelector<HTMLInputElement>('#prj-total-time-required-hours')!;
    expect([total.readOnly, total.value]).toEqual([true, '0']);
  });
});

describe('leavers', () => {
  const flagged = () => [
    project('Gone', { consultantNeedsReplacing: true, consultantReplaceReason: 'Left' }),
    project('Moved', { cjtNeedsReplacing: true, cjtReplaceReason: 'Moved team' }),
    project('Late', { time: { budget: 1, used: 2, remaining: -1, forecast: 2, pace: 1, state: 'Over' } }),
  ];

  it('flags the consultant and the CJT in words, on the project', async () => {
    data.projects = [project('p1', { consultantNeedsReplacing: true, consultantReplaceReason: 'Left', cjtNeedsReplacing: true, cjtReplaceReason: 'Moved team' })];
    await show('/consultancy/p1');
    expect(container.textContent).toContain('Needs a new consultant (has left)');
    expect(container.textContent).toContain('Needs a new CJT (has moved team)');
  });

  it.each([
    ['people', ['Gone', 'Moved']],
    ['time', ['Late']],
  ])('opens the list filtered from ?flag=%s', async (flag, names) => {
    data.projects = flagged();
    await show(`/consultancy?flag=${flag}`);
    expect([...container.querySelectorAll('tbody .table-link')].map((a) => a.textContent).sort()).toEqual(names);
    expect(chosenValue(byLabel('Filter projects by flag'))).toBe(flag);
    expect(container.querySelector('[data-testid="search"]')!.textContent).toBe('');
    await act(async () => chooseOption(byLabel('Filter projects by flag'), ''));
    expect(container.querySelectorAll('tbody .table-link')).toHaveLength(3);
    expect(container.querySelector('tbody .badge-red')!.textContent).toBe('Out of time');
    expect(container.textContent).toContain('Needs a new consultant (has left)');
    expect(container.textContent).toContain('Needs a new CJT (has moved team)');
  });
});
