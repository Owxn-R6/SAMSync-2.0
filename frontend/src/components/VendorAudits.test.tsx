import React, { act, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const audit = {
  id: 'v1', accountId: 'a1', publisher: 'Oracle', auditor: 'Made-up Auditors LLP', noticeDate: '2026-11-02', scope: 'Database', status: 'DataCollection',
  exposureValue: 250000, settledValue: null, nextDue: '2026-12-20', overdue: 1,
  milestones: [
    { id: 'm1', title: 'Data returned', dueDate: '2026-12-20', doneOn: null, overdue: true },
    { id: 'm2', title: 'Kick-off call', dueDate: '2026-11-10', doneOn: '2026-11-10', overdue: false },
  ],
};
let detail: Record<string, unknown> = {};
const apiJson = vi.fn<(...args: unknown[]) => Promise<unknown>>(async (path, _role, init) => {
  if (path === '/vendor-audits') return [{ accountName: 'Contoso', audit }];
  if ((init as { method?: string } | undefined)?.method === 'POST') return { playbook: 'Started the playbook "Audit defence" for Contoso with 1 tasks.', detail };
  return detail;
});
vi.mock('../api/client', () => ({ apiJson: (...args: unknown[]) => apiJson(...args) }));
let perms = new Set<string>();
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'CJT', can: (p: string) => perms.has(p) }) }));
const showToast = vi.fn();
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
// A native select, so the test can pick an option
vi.mock('./Combobox', () => ({ Combobox: (props: React.SelectHTMLAttributes<HTMLSelectElement>) => <select {...props} /> }));

const { VendorAuditsCard, VendorAuditsPortfolioCard } = await import('./VendorAudits');

async function render(node: ReactNode) {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<MemoryRouter>{node}</MemoryRouter>));
  return { container, unmount: () => act(() => root.unmount()) };
}

// Sets a field the way a person typing does, so React sees the change
function type(el: Element | null, value: string) {
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el!.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
}

const submit = (container: HTMLElement) =>
  act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));

describe('Vendor audits', () => {
  beforeEach(() => {
    perms = new Set(['accounts:write']);
    detail = { accountId: 'a1', canSeeMoney: true, playbooks: [{ id: 'p1', name: 'Audit defence' }], audits: [audit] };
    apiJson.mockClear();
    showToast.mockClear();
  });

  it('shows each audit with its key dates and pounds, and edit but no delete without delete rights', async () => {
    const { container, unmount } = await render(<VendorAuditsCard accountId="a1" />);
    const text = container.textContent!;
    expect(apiJson).toHaveBeenCalledWith('/vendor-audits/a1', 'CJT');
    expect(text).toContain('Data collection');
    expect(text).toContain('Data returned: due 20 Dec 2026 (overdue)');
    expect(text).toContain('Kick-off call: done 10 Nov 2026');
    expect(text).toContain('£250,000 / —');
    expect(container.querySelector('[aria-label="Edit the Oracle audit"]')).not.toBeNull();
    expect(container.querySelector('[aria-label="Delete the Oracle audit"]')).toBeNull();
    unmount();
  });

  it('hides the pounds when the API says this role cannot see them', async () => {
    detail = { ...detail, canSeeMoney: false, audits: [{ ...audit, exposureValue: null }] };
    const { container, unmount } = await render(<VendorAuditsCard accountId="a1" />);
    expect(container.textContent).not.toContain('Exposure');
    await act(async () => (container.querySelector('[aria-label="Edit the Oracle audit"]') as HTMLButtonElement).click());
    expect(container.querySelector('#audit-exposure')).toBeNull();
    unmount();
  });

  it('saves an edit with the key dates kept by id and no playbook', async () => {
    const { container, unmount } = await render(<VendorAuditsCard accountId="a1" />);
    await act(async () => (container.querySelector('[aria-label="Edit the Oracle audit"]') as HTMLButtonElement).click());
    expect(container.querySelector('#audit-playbook')).toBeNull();
    await act(async () => (container.querySelector('[aria-label="Remove key date 2"]') as HTMLButtonElement).click());
    await submit(container);
    expect(apiJson).toHaveBeenCalledWith('/vendor-audits/a1/v1', 'CJT', {
      method: 'PUT',
      body: {
        publisher: 'Oracle', auditor: 'Made-up Auditors LLP', noticeDate: '2026-11-02', scope: 'Database', status: 'DataCollection',
        exposureValue: 250000, settledValue: null, milestones: [{ id: 'm1', title: 'Data returned', dueDate: '2026-12-20', doneOn: null }], playbookId: null,
      },
    });
    unmount();
  });

  it('can start a playbook with a new audit and says so', async () => {
    const { container, unmount } = await render(<VendorAuditsCard accountId="a1" />);
    await act(async () => (Array.from(container.querySelectorAll('button')).find((b) => b.textContent === 'Add audit') as HTMLButtonElement).click());
    await act(async () => {
      type(container.querySelector('#audit-publisher'), 'IBM');
      type(container.querySelector('#audit-notice'), '2026-12-01');
      type(container.querySelector('#audit-playbook'), 'p1');
    });
    await submit(container);
    expect(apiJson).toHaveBeenCalledWith('/vendor-audits/a1', 'CJT', {
      method: 'POST',
      body: { publisher: 'IBM', auditor: null, noticeDate: '2026-12-01', scope: '', status: 'Notified', exposureValue: null, settledValue: null, milestones: [], playbookId: 'p1' },
    });
    expect(showToast).toHaveBeenCalledWith('Audit saved. Started the playbook "Audit defence" for Contoso with 1 tasks.');
    unmount();
  });

  it('lists open audits across customers, linked to their Plan tab', async () => {
    const { container, unmount } = await render(<VendorAuditsPortfolioCard />);
    expect(container.textContent).toContain('Open vendor audits (1)');
    expect(container.textContent).toContain('1 overdue');
    expect(container.querySelector('a[href="/accounts/a1?tab=plan"]')).not.toBeNull();
    unmount();
  });
});
