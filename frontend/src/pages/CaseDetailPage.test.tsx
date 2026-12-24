import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const base = {
  caseNumber: 'CS1', accountName: '', contactName: '', assignedUser: '', priority: 'P2', state: 'Open', isActive: true,
  isVendorCase: false, shortDescription: '', description: '', closeNotes: '', openedAt: '2026-12-01', caseSource: 'ServiceNow',
};
const data = {
  users: [],
  cases: [
    { ...base, id: 'unmapped', accountId: '' },
    { ...base, id: 'mapped', accountId: 'a2', accountName: 'Second Co' },
  ],
  accounts: [{ id: 'a1', name: 'First Co' }, { id: 'a2', name: 'Second Co' }],
  notes: [],
  updateCase: vi.fn(),
  deleteCase: vi.fn(),
  addNote: vi.fn(),
  deleteNote: vi.fn(),
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ can: () => true, role: 'Admin', currentUserName: 'Sam' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../components/CaseAiSummaryPanel', () => ({ CaseAiSummaryPanel: () => null }));
vi.mock('../components/CommentThread', () => ({ CommentThread: () => null }));
vi.mock('../api/client', () => ({ apiJson: () => Promise.resolve([]) }));

const { CaseDetailPage } = await import('./CaseDetailPage');

describe('CaseDetailPage customer', () => {
  let container: HTMLDivElement;
  let root: Root;
  const open = (id: string) =>
    act(() =>
      root.render(
        <MemoryRouter initialEntries={[`/cases/${id}`]}>
          <Routes>
            <Route path="/cases/:id" element={<CaseDetailPage />} />
          </Routes>
        </MemoryRouter>
      )
    );
  const customer = () => container.querySelector('#case-customer') as HTMLInputElement;
  const customerOptions = () => [...container.querySelectorAll('#case-customer-list [role="option"]')].map((o) => o.textContent);

  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
  });
  afterEach(() => act(() => root.unmount()));

  it('shows Not mapped for a case with no customer, not the first account', () => {
    open('unmapped');
    expect(customer().value).toBe('Not mapped');
  });

  it('shows the customer, with no Not mapped option, for a mapped case', () => {
    open('mapped');
    expect(customer().value).toBe('Second Co');
    expect(customerOptions()).not.toContain('Not mapped');
  });

  // From #195: the Priority label is tied to its select
  it('associates the Priority label with a dropdown', () => {
    open('mapped');
    const label = container.querySelector('label[for="case-priority"]');
    expect(label?.textContent).toBe('Priority');
    expect(container.querySelector('#case-priority')?.getAttribute('role')).toBe('combobox');
  });
});
