import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const api = vi.hoisted(() => ({
  get: vi.fn(async () => ({
    available: true,
    requireApprovalForFinal: false,
    designatedApproverUserIds: [],
    eligibleApprovers: [
      { id: 'u-lead', fullName: 'Lead One', email: 'lead@example.test', role: 'Lead' },
      { id: 'u-admin', fullName: 'Admin One', email: 'admin@example.test', role: 'Admin' },
    ],
  })),
  put: vi.fn(async () => ({})),
}));
vi.mock('../api/adminApi', () => ({ adminApi: api }));

const { SowApprovalCard } = await import('./SowApprovalCard');

describe('SowApprovalCard', () => {
  it('toggles approval policy, picks designated approvers, and saves', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<SowApprovalCard />));

    const saveBtn = [...container.querySelectorAll('button')].find((b) => b.textContent === 'Save')!;
    expect(saveBtn.disabled).toBe(true);
    expect(container.textContent).toContain('Leave unticked to allow any Lead or Admin other than the author.');

    const checkboxes = [...container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')];
    await act(async () => checkboxes[0].click());
    await act(async () => checkboxes[1].click());
    expect(saveBtn.disabled).toBe(false);

    await act(async () => saveBtn.click());
    expect(api.put).toHaveBeenCalledWith('/api/sow-approval', {
      requireApprovalForFinal: true,
      designatedApproverUserIds: ['u-lead'],
    });
    expect(container.textContent).toContain('Saved');

    act(() => root.unmount());
    container.remove();
  });
});
