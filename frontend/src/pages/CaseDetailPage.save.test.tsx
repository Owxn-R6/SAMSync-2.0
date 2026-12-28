import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '../context/ToastProvider';
import { chooseOption } from '../components/chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const theCase = { id: 'c1', caseNumber: 'CS1', contactName: 'Broken', accountId: 'a1', accountName: 'Acme', isActive: true };
const updateCase = vi.fn();
const data = {
  users: [],
  cases: [theCase],
  accounts: [],
  notes: [],
  updateCase,
  deleteCase: vi.fn(),
  addNote: vi.fn(),
  deleteNote: vi.fn(),
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Tester' }),
}));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  apiJson: vi.fn(async () => []),
}));

const { apiJson } = await import('../api/client');
const { CaseDetailPage } = await import('./CaseDetailPage');

describe('CaseDetailPage save', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(async () => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () =>
      root.render(
        <ToastProvider>
          <MemoryRouter initialEntries={['/cases/c1']}>
            <Routes>
              <Route path="/cases/:id" element={<CaseDetailPage />} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows the error and keeps the edit unsaved when the server rejects it', async () => {
    updateCase.mockRejectedValueOnce(new Error('Server said no'));
    const input = [...container.querySelectorAll('input')].find((i) => i.value === 'Broken')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, 'Edited');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    const save = [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Save')!;
    await act(async () => save.click());

    expect(container.querySelector('.toast-error')?.textContent).toContain('Server said no');
    expect(container.textContent).not.toContain('Saved case');
    expect(container.textContent).toContain('Unsaved Changes');
    expect(input.value).toBe('Edited');
  });

  it('saves with Ctrl+S', async () => {
    const input = [...container.querySelectorAll('input')].find((i) => i.value === 'Broken')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, 'Fixed');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    updateCase.mockResolvedValueOnce(undefined);
    await act(async () => {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 's', ctrlKey: true, cancelable: true }));
    });
    expect(updateCase).toHaveBeenLastCalledWith(expect.objectContaining({ contactName: 'Fixed' }));
  });

  it('previews the ServiceNow case with friendly labels, saying nothing is sent', async () => {
    vi.mocked(apiJson).mockResolvedValueOnce({ payload: { short_description: 'Broken' }, missing: ['assigned_to'], unmapped: ['priority: P9'] });
    const button = [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Preview ServiceNow case')!;
    await act(async () => button.click());
    expect(container.textContent).toContain('Nothing has been sent to ServiceNow');
    expect(container.textContent).toContain('Short description');
    expect(container.textContent).toContain('Assigned to');
    expect(container.textContent).toContain('Priority: P9');
    expect(container.textContent).not.toContain('short_description');
  });

  it('saves Active from State: Resolved and Closed take a case out of the open lists', async () => {
    const select = container.querySelector('#case-state')!;
    for (const [state, isActive] of [['Closed', false], ['Open', true], ['Resolved', false], ['Awaiting Customer', true]] as const) {
      updateCase.mockResolvedValueOnce(undefined);
      act(() => chooseOption(select, state));
      const save = [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Save')!;
      await act(async () => save.click());
      expect(updateCase).toHaveBeenLastCalledWith(expect.objectContaining({ state, isActive }));
    }
  });
});
