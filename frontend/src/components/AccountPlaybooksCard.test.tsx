import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { AccountPlaybooks } from './AccountPlaybooksCard';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data: AccountPlaybooks = {
  playbooks: [
    { id: 'pb-risk', name: 'At-risk', taskCount: 2 },
    { id: 'pb-onb', name: 'Onboarding', taskCount: 3 },
  ],
  runs: [
    {
      id: 'r1', playbookId: 'pb-risk', name: 'At-risk', startedAt: '2026-12-20T09:00:00Z', startedBy: 'the rule "Health fell below amber → recovery playbook"', closedAt: null, done: 1, total: 2,
      tasks: [
        { id: 't1', name: 'Call the customer: Contoso', done: true, dueDate: '2026-12-20', overdue: false, assignedTo: 'Sam' },
        { id: 't2', name: 'Review: Contoso', done: false, dueDate: '2026-12-21', overdue: true, assignedTo: null },
      ],
    },
  ],
};
const apiJson = vi.fn<(...args: unknown[]) => Promise<AccountPlaybooks>>(async () => data);
vi.mock('../api/client', () => ({ apiJson: (...args: unknown[]) => apiJson(...args) }));
let canWrite = true;
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant', can: () => canWrite }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

const { AccountPlaybooksCard } = await import('./AccountPlaybooksCard');

async function render() {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<AccountPlaybooksCard accountId="a1" />));
  return { container, root };
}

describe('AccountPlaybooksCard (issue #551)', () => {
  beforeEach(() => {
    canWrite = true;
    apiJson.mockClear();
  });

  it('shows progress and overdue tasks, offers only playbooks not already running, and ticks tasks off', async () => {
    const { container, root } = await render();
    expect(apiJson).toHaveBeenCalledWith('/playbooks/a1', 'Consultant');
    expect(container.textContent).toContain('1 of 2 done');
    expect(container.textContent).toContain('by An automation rule');
    expect(container.querySelectorAll('.badge-red')).toHaveLength(1);
    // At-risk is open, so only Onboarding can start
    expect([...container.querySelectorAll('[role="option"], option')].map((o) => o.textContent).join()).not.toContain('At-risk (2 tasks)');

    const boxes = container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]');
    await act(async () => boxes[1].click());
    expect(apiJson).toHaveBeenCalledWith('/playbooks/a1/tasks/t2', 'Consultant', { method: 'PUT', body: { done: true } });
    act(() => root.unmount());
  });

  it('is read-only without account rights', async () => {
    canWrite = false;
    const { container, root } = await render();
    expect(container.querySelector('#playbook-pick')).toBeNull();
    expect([...container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')].every((b) => b.disabled)).toBe(true);
    act(() => root.unmount());
  });
});
