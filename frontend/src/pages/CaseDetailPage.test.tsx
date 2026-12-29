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
    { ...base, id: 'vendor', caseNumber: '05137938', isVendorCase: true, caseSource: 'Flexera', accountId: '', linkedCaseIds: ['mapped'] },
    { ...base, id: 'by-ref', caseNumber: 'CS2', accountId: 'a1', customerReference: '05137938' },
  ],
  accounts: [{ id: 'a1', name: 'First Co' }, { id: 'a2', name: 'Second Co' }],
  notes: [],
  updateCase: vi.fn(),
  deleteCase: vi.fn(),
  setCaseLink: vi.fn(() => Promise.resolve()),
  addNote: vi.fn(),
  deleteNote: vi.fn(),
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data, useRecordNotes: () => {} }));
const who = { role: 'Admin' };
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ can: () => true, role: who.role, currentUserName: 'Sam' }) }));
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
  it.each([
    ['mapped', 'Managed in ServiceNow', true],
    ['vendor', 'Managed by Flexera', false],
  ])('makes what the sync owns read-only on the %s case (#693)', (id, hint, assigneeToo) => {
    open(id);
    const field = (name: string) => container.querySelector(name) as HTMLInputElement;
    expect(field('#case-state').disabled).toBe(true);
    expect(field('#case-assigned-user').disabled).toBe(assigneeToo);
    expect(field('#case-priority').disabled).toBe(false);
    expect(container.textContent).toContain(hint);
  });

  describe('linked cases (#484)', () => {
    const buttons = (label: string) => [...container.querySelectorAll('button')].filter((b) => b.textContent?.includes(label));
    afterEach(() => {
      who.role = 'Admin';
      data.setCaseLink.mockClear();
    });

    it('shows a vendor case\'s customer cases, and unlinks only the ones linked by hand', () => {
      open('vendor');
      const links = [...container.querySelectorAll('a')].map((a) => a.getAttribute('href'));
      expect(links).toContain('/cases/mapped');
      expect(links).toContain('/cases/by-ref');
      expect(buttons('Unlink')).toHaveLength(1);
      act(() => buttons('Unlink')[0].click());
      expect(data.setCaseLink).toHaveBeenCalledWith('vendor', 'mapped', false);
    });

    it('never offers CJT an unlink, but they can still link', () => {
      who.role = 'CJT';
      open('vendor');
      expect(buttons('Unlink')).toHaveLength(0);
      expect(buttons('Link')).toHaveLength(1);
    });

    it('links a case by its number, only when Sync has one of the other kind', () => {
      open('unmapped');
      const input = container.querySelector('input[aria-label="vendor case number to link"]') as HTMLInputElement;
      const link = buttons('Link')[0];
      const type = (value: string) =>
        act(() => {
          Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
          input.dispatchEvent(new Event('input', { bubbles: true }));
        });
      type('CS1');
      expect(link.disabled).toBe(true);
      type('05137938');
      expect(link.disabled).toBe(false);
      act(() => link.click());
      expect(data.setCaseLink).toHaveBeenCalledWith('unmapped', 'vendor', true);
    });
  });
});
