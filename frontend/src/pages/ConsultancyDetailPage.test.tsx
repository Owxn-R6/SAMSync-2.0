import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption } from '../components/chooseOption';
import { ToastProvider } from '../context/ToastProvider';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const project = {
  id: 'p1', projectName: 'Install', accountId: 'a1', accountName: 'Contoso', status: 'In Progress', workType: 'Implementation',
  consultant: 'Alex Reed', dueDate: '2027-01-14', waitingOn: 'a list of servers',
};
const updateProject = vi.fn(async () => {});
const data = {
  users: [], accounts: [], projects: [project], tasks: [] as unknown[], documents: [], notes: [],
  updateProject, upsertTask: vi.fn(), addNote: vi.fn(), deleteNote: vi.fn(),
  cases: [] as unknown[], allCasesLoaded: true, loadClosedCases: async () => {},
  addCase: vi.fn(async (c: Record<string, unknown>) => ({ ...c, id: 'c9', caseNumber: 'CS9' })),
};
const role = { canWrite: true };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Consultant', can: () => role.canWrite, currentUserName: 'Tester' }),
}));
const optionsPayload = {
  platforms: [
    { key: 'snow-atlas', label: 'Snow Atlas', description: 'Cloud', requirements: [] },
    { key: 'snow-license-manager', label: 'Snow License Manager', description: 'SLM', requirements: [] },
  ],
  connectors: [
    { key: 'microsoft-365', label: 'Microsoft 365', description: 'M365', requirements: [] },
    { key: 'adobe-cc', label: 'Adobe Creative Cloud', description: 'Adobe', requirements: [] },
  ],
  localComponents: [
    { key: 'inventory-gateway', label: 'Inventory Gateway / SIM Server', description: 'Gateway', requirements: [] },
  ],
};
const apiJson = vi.fn(async (url: string) =>
  url === '/document-generation/prerequisites/options' ? optionsPayload : []
);
const postBlob = vi.fn(async () => ({
  blob: new Blob(['%PDF-1.4']),
  filename: 'Install-technical-prerequisites.pdf',
}));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  apiJson: (...args: unknown[]) => apiJson(...(args as [string])),
  postBlob: (...args: unknown[]) => (postBlob as (...a: unknown[]) => unknown)(...args),
}));

const { ConsultancyDetailPage } = await import('./ConsultancyDetailPage');

describe('ConsultancyDetailPage: what Customer Journey reads in ORBIT', () => {
  let container: HTMLDivElement;
  let root: Root;
  const field = (id: string) => container.querySelector<HTMLInputElement>(`#${id}`)!;
  let search = '';
  const Where = () => {
    search = useLocation().search;
    return null;
  };
  const show = (url = '/consultancy/p1') =>
    act(async () =>
      root.render(
        <ToastProvider>
          <MemoryRouter initialEntries={[url]}>
            <Where />
            <Routes>
              <Route path="/consultancy/:id" element={<ConsultancyDetailPage />} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );

  beforeEach(() => {
    role.canWrite = true;
    updateProject.mockClear();
    apiJson.mockClear();
    postBlob.mockClear();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows when it finishes and what it waits on, and saves both, also when they are emptied', async () => {
    await show();
    expect([field('prj-due-date').value, field('prj-waiting-on').value]).toEqual(['2027-01-14', 'a list of servers']);
    for (const id of ['prj-due-date', 'prj-waiting-on']) {
      act(() => {
        Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(field(id), '');
        field(id).dispatchEvent(new Event('input', { bubbles: true }));
      });
    }
    const save = [...container.querySelectorAll('button')].find((b) => /^Save/.test(b.textContent?.trim() ?? ''))!;
    await act(async () => save.click());
    expect(updateProject).toHaveBeenCalledWith(expect.objectContaining({ id: 'p1', dueDate: '', waitingOn: '' }));
  });

  it("can't be changed by somebody who can only read projects", async () => {
    role.canWrite = false;
    await show();
    expect([field('prj-due-date').disabled, field('prj-waiting-on').disabled]).toEqual([true, true]);
  });

  const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent!.trim().startsWith(text))!;
  const byLabel = (label: string) => container.querySelector<HTMLInputElement>(`[aria-label="${label}"]`)!;
  const type = (input: HTMLInputElement, value: string) =>
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
  const leave = (input: HTMLInputElement) => act(async () => input.dispatchEvent(new FocusEvent('focusout', { bubbles: true })));

  it('adds a task with no booked date', async () => {
    await show('/consultancy/p1?tab=tasks');
    type(byLabel('New consultancy task'), 'Fake task');
    await act(async () => button('Add Task').click());
    expect(data.upsertTask).toHaveBeenLastCalledWith(expect.objectContaining({ taskName: 'Fake task', bookedDate: '' }));
  });

  it("saves a task's booked date and hours, and puts back hours that are out of range", async () => {
    data.tasks = [{ id: 't1', projectId: 'p1', taskName: 'Audit', status: 'New', estimatedHours: 4, bookedDate: '', assignedTo: '' }];
    data.upsertTask.mockClear();
    await show('/consultancy/p1?tab=tasks');
    const date = byLabel('Booked date of Audit');
    await leave(date);
    expect(data.upsertTask).not.toHaveBeenCalled();
    type(date, '2027-02-03');
    await leave(date);
    expect(data.upsertTask).toHaveBeenLastCalledWith(expect.objectContaining({ id: 't1', bookedDate: '2027-02-03' }));
    const hours = byLabel('Estimated hours of Audit');
    type(hours, '12');
    await leave(hours);
    expect(data.upsertTask).toHaveBeenLastCalledWith(expect.objectContaining({ id: 't1', estimatedHours: 12 }));
    data.upsertTask.mockClear();
    type(hours, '1001');
    await leave(hours);
    expect(data.upsertTask).not.toHaveBeenCalled();
    expect(hours.value).toBe('4');
    data.tasks = [];
  });

  it('saves a project with no CJT yet, saying it needs one, and keeps decimal hours', async () => {
    await show();
    expect(field('prj-cjt').value).toBe('Needs a CJT');
    type(field('prj-total-time-required-hours'), '22.5');
    await act(async () => button('Save').click());
    expect(updateProject).toHaveBeenCalledWith(expect.objectContaining({ estimatedHours: 22.5 }));
    await act(async () => button('Discard').click());
  });

  it('keeps the tab in the address', async () => {
    await show('/consultancy/p1?tab=documents');
    expect(container.textContent).toContain('Linked Documents');
    await act(async () => button('Tasks').click());
    expect(search).toBe('?tab=tasks');
  });

  it("links to a new document for the project's customer", async () => {
    await show('/consultancy/p1?tab=documents');
    expect(container.querySelector('a[href="/documents?new=1&account=a1"]')!.textContent).toContain('New document');
  });

  it('saves on Ctrl+S', async () => {
    await show();
    type(field('prj-waiting-on'), 'sign-off');
    await act(async () => window.dispatchEvent(new KeyboardEvent('keydown', { key: 's', ctrlKey: true })));
    expect(updateProject).toHaveBeenCalledWith(expect.objectContaining({ waitingOn: 'sign-off' }));
  });

  it('opens the technical prerequisites modal, submits selected options, and downloads the PDF', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:prereq');
    URL.revokeObjectURL = vi.fn();
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);

    await show();
    const openBtn = [...container.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Technical prerequisites (PDF)')
    )!;
    await act(async () => openBtn.click());

    expect(apiJson).toHaveBeenCalledWith('/document-generation/prerequisites/options', 'Consultant');
    const dialog = container.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain('Contoso — Install');

    await act(async () => {
      chooseOption(dialog.querySelector('#prereq-platform')!, 'snow-atlas');
    });

    const checkboxes = [...dialog.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')];
    await act(async () => {
      checkboxes[0].click(); // Microsoft 365
      checkboxes[2].click(); // Inventory Gateway / SIM Server
    });

    const downloadBtn = [...dialog.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Download PDF')
    )!;
    await act(async () => downloadBtn.click());

    expect(postBlob).toHaveBeenCalledWith(
      '/document-generation/projects/p1/prerequisites-pdf',
      'Consultant',
      {
        platform: 'snow-atlas',
        connectors: ['microsoft-365'],
        localComponents: ['inventory-gateway'],
        sowTitle: null,
      }
    );
    expect(click).toHaveBeenCalledTimes(1);
    expect(container.querySelector('[role="dialog"]')).toBeNull();
    click.mockRestore();
  });

  it('shows an error alert in the prerequisites modal when PDF generation fails', async () => {
    postBlob.mockRejectedValueOnce(new Error('PDF renderer is currently unavailable.'));
    await show();
    const openBtn = [...container.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Technical prerequisites (PDF)')
    )!;
    await act(async () => openBtn.click());

    const dialog = container.querySelector('[role="dialog"]')!;
    const downloadBtn = [...dialog.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Download PDF')
    )!;
    await act(async () => downloadBtn.click());

    expect(container.querySelector('[role="dialog"] [role="alert"]')?.textContent).toContain(
      'PDF renderer is currently unavailable.'
    );
  });
});

describe('ConsultancyDetailPage: cases from a project (issue #654)', () => {
  let container: HTMLDivElement;
  let root: Root;
  const button = (name: string) =>
    [...document.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name);
  const value = (id: string) => document.querySelector<HTMLInputElement>(`#${id}`)!.value;
  const show = (url: string) =>
    act(async () =>
      root.render(
        <ToastProvider>
          <MemoryRouter initialEntries={[url]}>
            <Routes>
              <Route path="/consultancy/:id" element={<ConsultancyDetailPage />} />
              <Route path="/cases/:id" element={<p>case page</p>} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );

  beforeEach(() => {
    role.canWrite = true;
    data.tasks = [{ id: 't1', projectId: 'p1', taskName: 'Healthcheck', status: 'Completed', bookedDate: '', estimatedHours: 4, assignedTo: '' }];
    data.cases = [{ id: 'c1', consultancyProjectId: 'p1', caseNumber: 'CS1', shortDescription: 'Old one', priority: 'P3', state: 'Open' }];
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    data.tasks = [];
    data.cases = [];
  });

  it("lists the project's cases, and prefills a new one from the project", async () => {
    await show('/consultancy/p1');
    expect(container.querySelector('a[href="/cases/c1"]')?.textContent).toBe('CS1');
    await act(async () => button('Create case')!.click());
    expect(value('new-case-title')).toBe('Install');
    expect(document.querySelector('[role="dialog"]')!.textContent).toContain('Contoso');
    await act(async () => button('Cancel')!.click());
    expect(document.querySelector('[role="dialog"]')).toBeNull();
  });

  it('prefills from a task and creates the case, linked to the project', async () => {
    await show('/consultancy/p1?tab=tasks');
    await act(async () => button('Create case from Healthcheck')!.click());
    expect(value('new-case-title')).toBe('Install: Healthcheck');
    expect(value('new-case-description')).toContain('Task "Healthcheck" (Completed) on project "Install".');
    await act(async () => document.querySelector<HTMLFormElement>('[role="dialog"] form')!.requestSubmit());
    expect(data.addCase).toHaveBeenCalledWith(
      expect.objectContaining({ consultancyProjectId: 'p1', accountId: 'a1', accountName: 'Contoso', shortDescription: 'Install: Healthcheck' })
    );
    expect(container.textContent).toContain('case page');
  });

  it('offers no Create case to a role without it', async () => {
    role.canWrite = false;
    await show('/consultancy/p1?tab=tasks');
    expect(button('Create case')).toBeUndefined();
    expect(button('Create case from Healthcheck')).toBeUndefined();
  });
});

describe('ConsultancyDetailPage: a project that starts with its SOW (issue #770)', () => {
  let container: HTMLDivElement;
  let root: Root;
  const show = () =>
    act(async () =>
      root.render(
        <ToastProvider>
          <MemoryRouter initialEntries={['/consultancy/p1?tab=tasks']}>
            <Routes>
              <Route path="/consultancy/:id" element={<ConsultancyDetailPage />} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );
  beforeEach(() => {
    role.canWrite = true;
    Object.assign(project, { sowRequired: true, sowState: 'None' });
    container = document.createElement('div');
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    Object.assign(project, { sowRequired: false, sowState: undefined });
  });

  it('takes no other task until there is a SOW', async () => {
    await show();
    expect(container.querySelector('[aria-label="New consultancy task"]')).toBeNull();
    expect(container.textContent).toContain('Add the statement of work before adding other tasks.');
  });

  it('does once somebody has chosen to go ahead without it', async () => {
    apiJson.mockResolvedValueOnce({ override: { by: 'Ada Lead', at: '2026-02-01', reason: 'Order is in' } } as never);
    await show();
    expect(container.querySelector('[aria-label="New consultancy task"]')).not.toBeNull();
  });
});
