import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '../context/ToastProvider';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const project = {
  id: 'p1', projectName: 'Install', accountId: 'a1', accountName: 'Contoso', status: 'In Progress', workType: 'Implementation',
  consultant: 'Alex Reed', dueDate: '2027-01-14', waitingOn: 'a list of servers',
};
const updateProject = vi.fn(async () => {});
const data = {
  users: [], accounts: [], projects: [project], tasks: [], documents: [], notes: [],
  updateProject, upsertTask: vi.fn(), addNote: vi.fn(), deleteNote: vi.fn(),
};
const role = { canWrite: true };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Consultant', can: () => role.canWrite, currentUserName: 'Tester' }),
}));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  apiJson: vi.fn(async () => []),
}));

const { ConsultancyDetailPage } = await import('./ConsultancyDetailPage');

describe('ConsultancyDetailPage: what Customer Journey reads in ORBIT', () => {
  let container: HTMLDivElement;
  let root: Root;
  const field = (id: string) => container.querySelector<HTMLInputElement>(`#${id}`)!;
  const show = () =>
    act(async () =>
      root.render(
        <ToastProvider>
          <MemoryRouter initialEntries={['/consultancy/p1']}>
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
});
