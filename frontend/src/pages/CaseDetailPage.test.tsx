import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const supportCase = {
  id: 'CS-1',
  caseNumber: 'CS-1',
  accountId: 'a1',
  accountName: 'Contoso',
  shortDescription: 'Printer offline',
  description: '',
  closeNotes: '',
  contactName: 'Pat',
  assignedUser: 'Sam',
  state: 'Open',
  priority: 'P2',
  isActive: true,
  isVendorCase: false,
  caseSource: 'Manual',
  openedAt: '2026-12-01T00:00:00Z',
  updatedOnSn: '',
};
const data = {
  cases: [supportCase],
  accounts: [{ id: 'a1', name: 'Contoso' }],
  notes: [],
  updateCase: vi.fn(),
  deleteCase: vi.fn(),
  addNote: vi.fn(),
  deleteNote: vi.fn(),
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', can: () => true }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: vi.fn() }) }));
vi.mock('../api/client', () => ({ apiJson: () => Promise.resolve([]) }));
vi.mock('../components/CommentThread', () => ({ CommentThread: () => null }));
vi.mock('../components/CaseAiSummaryPanel', () => ({ CaseAiSummaryPanel: () => null }));

const { CaseDetailPage } = await import('./CaseDetailPage');

describe('CaseDetailPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter initialEntries={['/cases/CS-1']}>
          <Routes>
            <Route path="/cases/:id" element={<CaseDetailPage />} />
          </Routes>
        </MemoryRouter>
      )
    );
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('associates the Priority label with a select', () => {
    const label = container.querySelector('label[for="case-priority"]');
    expect(label?.textContent).toBe('Priority');
    expect(container.querySelector('#case-priority')?.tagName).toBe('SELECT');
  });
});
