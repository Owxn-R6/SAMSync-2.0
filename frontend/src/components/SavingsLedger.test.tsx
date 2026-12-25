import { act, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const totals = { potential: 17000.5, realised: 14000, realisedThisYear: 9000, hardSavingRealised: 9000, costAvoidanceRealised: 5000, count: 2 };
const ledger = {
  accountId: 'a1',
  totals,
  items: [
    { id: 's1', title: 'Remove unused SQL cores', publisher: 'Microsoft', product: 'SQL Server', kind: 'HardSaving', status: 'Realised', potentialValue: 12000.5, realisedValue: 9000, realisedOn: '2027-02-01', ownerUserId: 'u-jo', ownerName: 'Jo', sourceNote: 'Licence position' },
    { id: 's2', title: 'Avoided true-up', publisher: null, product: null, kind: 'CostAvoidance', status: 'InProgress', potentialValue: 5000, realisedValue: null, realisedOn: null, ownerUserId: null, sourceNote: '' },
  ],
};
const summary = { totals, accounts: [{ accountId: 'a1', accountName: 'Contoso', totals }] };
const apiJson = vi.fn<(...args: unknown[]) => Promise<unknown>>(async (path) => (path === '/account-savings/summary' ? summary : ledger));
vi.mock('../api/client', () => ({ apiJson: (...args: unknown[]) => apiJson(...args) }));
let perms = new Set<string>();
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'CJT', can: (p: string) => perms.has(p) }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ users: [{ id: 'u-jo', fullName: 'Jo', isActive: true }] }) }));

const { SavingsLedgerCard, SavingsSummaryCard } = await import('./SavingsLedger');

async function render(node: ReactNode) {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<MemoryRouter>{node}</MemoryRouter>));
  return { container, unmount: () => act(() => root.unmount()) };
}

describe('Savings ledger', () => {
  beforeEach(() => {
    perms = new Set(['consultancy:finance', 'accounts:write']);
    apiJson.mockClear();
  });

  it('shows the totals and each saving, with edit but no delete for CJT', async () => {
    const { container, unmount } = await render(<SavingsLedgerCard accountId="a1" />);
    const text = container.textContent!;
    expect(apiJson).toHaveBeenCalledWith('/account-savings/a1', 'CJT');
    expect(text).toContain('£17,001');
    expect(text).toContain('£14,000');
    expect(text).toContain('£9,000 hard, £5,000 avoided');
    expect(text).toContain('£9,000 on 2027-02-01');
    expect(text).toContain('In progress');
    expect(text).toContain('Cost avoidance');
    expect(container.querySelector('[aria-label="Edit Avoided true-up"]')).not.toBeNull();
    expect(container.querySelector('[aria-label="Delete Avoided true-up"]')).toBeNull();
    unmount();
  });

  it('saves an edit with numbers for the pounds', async () => {
    const { container, unmount } = await render(<SavingsLedgerCard accountId="a1" />);
    await act(async () => (container.querySelector('[aria-label="Edit Avoided true-up"]') as HTMLButtonElement).click());
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(apiJson).toHaveBeenCalledWith('/account-savings/a1/s2', 'CJT', {
      method: 'PUT',
      body: { title: 'Avoided true-up', publisher: null, product: null, kind: 'CostAvoidance', status: 'InProgress', potentialValue: 5000, realisedValue: null, realisedOn: null, ownerUserId: null, sourceNote: '' },
    });
    unmount();
  });

  it('shows and asks for nothing without finance access', async () => {
    perms = new Set(['accounts:write']);
    const ledgerCard = await render(<SavingsLedgerCard accountId="a1" />);
    const summaryCard = await render(<SavingsSummaryCard />);
    expect(ledgerCard.container.textContent).toBe('');
    expect(summaryCard.container.textContent).toBe('');
    expect(apiJson).not.toHaveBeenCalled();
    ledgerCard.unmount();
    summaryCard.unmount();
  });

  it('shows the portfolio totals with each customer linked to their Plan tab', async () => {
    const { container, unmount } = await render(<SavingsSummaryCard />);
    expect(container.textContent).toContain('2 savings across 1 customer');
    expect(container.querySelector('a[href="/accounts/a1?tab=plan"]')).not.toBeNull();
    unmount();
  });
});
