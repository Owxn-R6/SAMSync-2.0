import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes, useLocation, useNavigationType } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '../context/ToastProvider';
import { mockDocuments } from '../data/mockData';
import { installDialogFocus } from '../utils/dialogFocus';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const doc = mockDocuments[0];
const sowDoc = { ...doc, id: 'doc-sow', documentName: 'Customer SOW', format: 'Statement of Work' as const, status: 'Draft' as const };
const updateDocument = vi.fn(async (d: typeof doc) => d);
const data = {
  users: [],
  documents: [doc, sowDoc],
  servers: [],
  loadServers: vi.fn(async () => {}),
  accountProducts: [],
  contacts: [],
  updateDocument,
  addServer: vi.fn(),
  updateServer: vi.fn(),
  patchLocalDocument: vi.fn(),
  refreshDocuments: vi.fn(async () => {}),
  documentError: null,
  clearDocumentError: vi.fn(),
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Tester' }),
}));
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  apiJson: vi.fn(async (path: string) =>
    path === '/documents/sow-approval-settings' ? { requireApprovalForFinal: true } : []
  ),
  fetchWithFallback: vi.fn(async () => ({ data: [] })),
}));

const { DocumentDetailPage } = await import('./DocumentDetailPage');
// Tabs and drawers load on first use: fetched up front so one act() is enough to show them
await Promise.all(Object.values(import.meta.glob(['./documentDetail/*{Tab,Drawer}.tsx'])).map((load) => load()));

const Address = () => <output>{`${useNavigationType()} ${useLocation().search}`}</output>;

const tick = () => act(() => new Promise((r) => setTimeout(r)));

describe('DocumentDetailPage', () => {
  let container: HTMLDivElement;
  let root: Root;
  let uninstall: () => void;

  const button = (text: string) =>
    [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)!;
  const type = (el: HTMLInputElement | HTMLTextAreaElement, value: string) =>
    act(() => {
      const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
      Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
      el.dispatchEvent(new Event('input', { bubbles: true }));
    });
  const escape = () =>
    act(() => {
      document.activeElement!.dispatchEvent(
        new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })
      );
    });

  beforeEach(async () => {
    uninstall = installDialogFocus();
    updateDocument.mockClear();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () =>
      root.render(
        <ToastProvider>
          <MemoryRouter initialEntries={[`/documents/${doc.id}`]}>
            <Address />
            <Routes>
              <Route path="/documents/:id" element={<DocumentDetailPage />} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    uninstall();
    vi.restoreAllMocks();
  });

  it('keeps unsaved edits across tabs, saves with Ctrl+S, and Discard puts them back', async () => {
    const name = () => container.querySelector('#doc-document-name') as HTMLInputElement;
    type(name(), 'Edited name');
    expect(container.textContent).toContain('Unsaved Changes');

    await act(async () => button('Sign-Off').click());
    expect(name()).toBeNull();
    await act(async () => button('Document Details').click());
    expect(name().value).toBe('Edited name');

    await act(async () => button('Sign-Off').click());
    type(container.querySelector('#doc-number-of-days-in-hours') as HTMLInputElement, '5');
    expect((container.querySelector('#doc-consultancy-days-computed') as HTMLInputElement).value).toBe(
      String(5 + doc.daysOutOfHours)
    );

    act(() => button('Discard').click());
    expect(name().value).toBe(doc.documentName);
    expect(container.textContent).not.toContain('Unsaved Changes');

    type(name(), 'Saved by shortcut');
    await act(async () => {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 's', ctrlKey: true, cancelable: true }));
    });
    expect(updateDocument).toHaveBeenCalledWith(expect.objectContaining({ documentName: 'Saved by shortcut' }));
  });

  it('asks "Discard changes?" before Esc closes an edited drawer, and saving adds to the draft', async () => {
    const asked = () => document.querySelector<HTMLElement>('[role="alertdialog"]');
    const answer = (text: string) =>
      act(async () => [...asked()!.querySelectorAll('button')].find((b) => b.textContent === text)!.click());
    await act(async () => button('Healthcheck Advice').click());
    await act(async () => button('New Recommendation').click());
    await tick();
    const comment = container.querySelector('#doc-comment') as HTMLTextAreaElement;
    expect(container.querySelector('.drawer')).not.toBeNull();

    type(comment, 'Check the agents');
    escape();
    expect(asked()?.textContent).toContain('Discard changes?');
    await answer('Cancel');
    expect(container.querySelector('.drawer')).not.toBeNull();
    expect(comment.value).toBe('Check the agents');

    await act(async () => button('Save Recommendation').click());
    expect(container.querySelector('.drawer')).toBeNull();
    expect(container.textContent).toContain('Check the agents');
    expect(container.textContent).toContain('Unsaved Changes');

    await act(async () => button('New Recommendation').click());
    await tick();
    type(container.querySelector('#doc-comment') as HTMLTextAreaElement, 'Throw away');
    escape();
    await answer('Discard changes');
    await tick();
    expect(container.querySelector('.drawer')).toBeNull();
    expect(container.textContent).not.toContain('Throw away');
  });

  it('writes the tab to the URL without adding history', async () => {
    await act(async () => button('Sign-Off').click());
    expect(container.querySelector('output')!.textContent).toBe('REPLACE ?tab=signoff');
    await act(async () => button('Document Details').click());
    expect(container.querySelector('output')!.textContent).toBe('REPLACE ');
  });

  it('opens the tab named in the URL', async () => {
    const other = document.body.appendChild(document.createElement('div'));
    const otherRoot = createRoot(other);
    await act(async () =>
      otherRoot.render(
        <ToastProvider>
          <MemoryRouter initialEntries={[`/documents/${doc.id}?tab=signoff`]}>
            <Routes>
              <Route path="/documents/:id" element={<DocumentDetailPage />} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );
    expect(other.querySelector('.tab-btn.active')?.textContent).toBe('Sign-Off');
    act(() => otherRoot.unmount());
    other.remove();
  });

  it('blocks direct Final generation and selection on a Statement of Work when approval is required', async () => {
    const sowContainer = document.body.appendChild(document.createElement('div'));
    const sowRoot = createRoot(sowContainer);
    await act(async () =>
      sowRoot.render(
        <ToastProvider>
          <MemoryRouter initialEntries={['/documents/doc-sow']}>
            <Routes>
              <Route path="/documents/:id" element={<DocumentDetailPage />} />
            </Routes>
          </MemoryRouter>
        </ToastProvider>
      )
    );
    await tick();

    expect(sowContainer.textContent).toContain('Statements of Work require review approval before being marked Final.');
    const finalBtn = [...sowContainer.querySelectorAll('button')].find((b) => b.textContent?.includes('Generate Final PDF'))!;
    expect(finalBtn.disabled).toBe(true);
    const draftBtn = [...sowContainer.querySelectorAll('button')].find((b) => b.textContent?.includes('Generate Draft PDF'))!;
    expect(draftBtn.disabled).toBe(false);
    const finalOpt = sowContainer.querySelector('#doc-document-status option[value="Final"]') as HTMLOptionElement | null;
    if (finalOpt) expect(finalOpt.disabled).toBe(true);

    act(() => sowRoot.unmount());
    sowContainer.remove();
  });
});
