import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption, optionValues } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const plan = {
  accountId: 'a1',
  qbrCadenceMonths: 3,
  qbrOwnerUserId: 'u-sam',
  qbrOwnerName: 'Sam',
  lastQbr: '2026-05-01',
  nextQbrDue: '2026-08-01',
  qbrOverdue: true,
  items: [
    { id: 'i1', kind: 'Risk', title: 'Budget cut', notes: '', ownerUserId: 'u-jo', ownerName: 'Jo', reviewDate: '2026-06-01', reviewOverdue: true },
    { id: 'i2', kind: 'Opportunity', title: 'Optimisation workshop', notes: 'Spend review', ownerUserId: null, reviewDate: null, reviewOverdue: false },
  ],
};
const apiJson = vi.fn<(...args: unknown[]) => Promise<typeof plan>>(async () => plan);
const getBlob = vi.fn<(...args: unknown[]) => Promise<{ blob: Blob; filename: string }>>(async () => ({ blob: new Blob(['%PDF']), filename: 'QBR pack Contoso.pdf' }));
vi.mock('../api/client', () => ({ apiJson: (...args: unknown[]) => apiJson(...args), getBlob: (...args: unknown[]) => getBlob(...args) }));
let role = 'Consultant';
const can = (p: string) => role !== 'CJT' || p !== 'accounts:delete';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ currentUserName: 'Sam', role, can }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
const addProject = vi.fn(async (p: { projectName: string }) => ({ ...p, id: 'p-new' }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    users: [{ id: 'u-sam', fullName: 'Sam', isActive: true, workKinds: ['tasks'] }, { id: 'u-jo', fullName: 'Jo', isActive: true, workKinds: ['projectCjt'] }],
    addProject,
  }),
}));

const { AccountPlanCard } = await import('./AccountPlanCard');

async function render() {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () =>
    root.render(
      <MemoryRouter>
        <AccountPlanCard accountId="a1" accountName="Contoso" />
      </MemoryRouter>
    )
  );
  return { container, root };
}

describe('AccountPlanCard', () => {
  beforeEach(() => {
    role = 'Consultant';
    apiJson.mockClear();
  });

  it('shows the QBR due date and overdue reviews, with delete only for roles that may delete', async () => {
    const { container, root } = await render();
    expect(apiJson).toHaveBeenCalledWith('/account-plans/a1', 'Consultant');
    expect(container.textContent).toContain('1 Aug 2026');
    expect(container.textContent).toContain('Budget cut');
    expect(container.querySelectorAll('.badge-red')).toHaveLength(2);
    expect(container.querySelector('[aria-label="Delete Budget cut"]')).not.toBeNull();
    act(() => root.unmount());

    role = 'CJT';
    const cjt = await render();
    expect(cjt.container.querySelector('[aria-label="Edit Budget cut"]')).not.toBeNull();
    expect(cjt.container.querySelector('[aria-label="Delete Budget cut"]')).toBeNull();
    act(() => cjt.root.unmount());
  });

  it('turns an opportunity into a consultancy project and links it to the plan item', async () => {
    const { container, root } = await render();
    const make = [...container.querySelectorAll('button')].filter((b) => b.textContent === 'Make consultancy project');
    expect(make).toHaveLength(1);
    await act(async () => make[0].click());
    const create = [...container.querySelectorAll('button')].find((b) => b.textContent === 'Create project')!;
    expect(create.disabled).toBe(true);
    const picker = container.querySelector('#plan-cjt')!;
    expect(optionValues(picker)).toEqual(['', 'u-jo']);
    await act(async () => chooseOption(picker, 'u-jo'));
    await act(async () => { create.closest('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(addProject).toHaveBeenCalledWith(expect.objectContaining({ cjtUserId: 'u-jo', projectName: 'Optimisation workshop', accountId: 'a1', accountName: 'Contoso', description: 'Spend review' }));
    expect(apiJson).toHaveBeenCalledWith('/account-plans/a1/items/i2', 'Consultant', {
      method: 'PUT',
      body: { kind: 'Opportunity', title: 'Optimisation workshop', notes: 'Spend review', ownerUserId: null, reviewDate: null, consultancyProjectId: 'p-new' },
    });
    act(() => root.unmount());
  });

  it('downloads the QBR pack PDF for the account', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:pack');
    URL.revokeObjectURL = vi.fn();
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const { container, root } = await render();
    const button = [...container.querySelectorAll('button')].find((b) => b.textContent === 'QBR pack (PDF)');
    await act(async () => button!.click());
    expect(getBlob).toHaveBeenCalledWith('/account-plans/a1/qbr-pack', 'Consultant');
    expect(click).toHaveBeenCalledTimes(1);
    click.mockRestore();
    act(() => root.unmount());
  });
});
