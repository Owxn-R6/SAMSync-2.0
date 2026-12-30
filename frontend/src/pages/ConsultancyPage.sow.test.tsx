import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { chooseOption, optionValues } from '../components/chooseOption';
import { ToastProvider } from '../context/ToastProvider';
import { ConsultancyProject } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data = {
  projects: [], accounts: [{ id: 'a1', name: 'Contoso' }], tasks: [],
  users: [
    { id: 'u-cj', fullName: 'Cas Jay', isActive: true, workKinds: ['projectCjt'] },
    { id: 'u-tech', fullName: 'Tec Nick', isActive: true, workKinds: ['projects'] },
  ],
  addProject: vi.fn(async (p: ConsultancyProject) => p), upsertTask: vi.fn(),
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Tester' }) }));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  fetchWithFallback: async () => ({ data: [{ id: 'tpl-1', name: 'Standard', tasks: [{ name: 'Kick-off', estimatedHours: 2, dueDays: 0 }] }], fromApi: true }),
}));

const { ConsultancyPage } = await import('./ConsultancyPage');

describe('New consultancy project', () => {
  it('is not sent without a CJT, offers only Customer Journey people, and keeps decimal hours', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ToastProvider><MemoryRouter><ConsultancyPage /></MemoryRouter></ToastProvider>));
    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent!.includes('New Consultancy Project'))!.click());
    const type = (id: string, value: string) =>
      act(() => {
        const input = container.querySelector<HTMLInputElement>(id)!;
        Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
        input.dispatchEvent(new Event('input', { bubbles: true }));
      });
    const submit = () => act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    type('#new-prj-name', 'Contoso Upgrade');
    type('#new-prj-hours', '22.5');
    await submit();
    expect(data.addProject).not.toHaveBeenCalled();
    expect(container.querySelector('[role="alert"]')!.textContent).toBe('Pick the CJT who manages this project.');
    const picker = container.querySelector('#new-prj-cjt')!;
    expect(optionValues(picker)).toEqual(['', 'u-cj']);
    await act(async () => chooseOption(picker, 'u-cj'));
    await submit();
    expect(data.addProject).toHaveBeenCalledWith(expect.objectContaining({ cjtUserId: 'u-cj', cjt: 'Cas Jay', estimatedHours: 22.5 }));
    data.addProject.mockClear();
    act(() => root.unmount());
  });

  it("sends the template's id and leaves the tasks to the server", async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ToastProvider><MemoryRouter><ConsultancyPage /></MemoryRouter></ToastProvider>));
    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent!.includes('New Consultancy Project'))!.click());
    expect(container.textContent).toContain('starts with its statement of work');
    const name = container.querySelector<HTMLInputElement>('#new-prj-name')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(name, 'Contoso Upgrade');
      name.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => chooseOption(container.querySelector('#new-prj-template')!, 'tpl-1'));
    await act(async () => chooseOption(container.querySelector('#new-prj-cjt')!, 'u-cj'));
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(data.addProject).toHaveBeenCalledWith(expect.objectContaining({ taskTemplateId: 'tpl-1', status: 'New' }));
    expect(data.upsertTask).not.toHaveBeenCalled();
    act(() => root.unmount());
  });
});
