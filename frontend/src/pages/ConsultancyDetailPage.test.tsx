import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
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
  users: [], accounts: [], projects: [project], tasks: [], documents: [], notes: [],
  updateProject, upsertTask: vi.fn(), addNote: vi.fn(), deleteNote: vi.fn(),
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
