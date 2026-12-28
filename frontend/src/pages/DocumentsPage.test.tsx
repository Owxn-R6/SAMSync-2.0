import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const doc = (id: string, consultant: string) =>
  ({ id, documentName: id, accountName: 'Contoso', consultant, documentDate: '2026-01-01', status: 'Draft' });
const data = { documents: [doc('mine', 'Kim Test'), doc('theirs', 'Alex Test')], accounts: [], projects: [] };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => {} }) }));
vi.mock('../api/client', () => ({ fetchWithFallback: async () => ({ data: [] }) }));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Admin', can: () => true, currentUserName: 'Kim Test', isAuthenticatedMode: false }),
}));

const { DocumentsPage } = await import('./DocumentsPage');

describe('DocumentsPage', () => {
  let container: HTMLDivElement;
  let root: Root;
  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
    act(() => root.render(<MemoryRouter><DocumentsPage /></MemoryRouter>));
  });
  afterEach(() => act(() => root.unmount()));

  it('never fills Consultant with a sample name when the user has no name', () => {
    act(() => [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'New Document')!.click());
    expect(container.querySelector<HTMLInputElement>('#new-doc-consultant')!.value).toBe('');
  });

  it('narrows to my documents, and Clear filters brings the rest back', () => {
    const names = () => [...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
    act(() => container.querySelector<HTMLInputElement>('#my-documents')!.click());
    expect(names()).toEqual(['mine']);
    const clear = [...container.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters')!;
    act(() => clear.click());
    expect(names()).toHaveLength(2);
  });
});
