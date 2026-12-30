import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import type { SamDocument } from '../../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let answer: unknown = { state: 'Signed', totalHours: 20 };
const apiJson = vi.fn(async () => answer);
vi.mock('../../api/client', () => ({ apiJson: () => apiJson() }));
vi.mock('../../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant' }) }));

const { SignOffTab } = await import('./SignOffTab');

const draft = { projectId: 'p1', daysInBusinessHours: 1, projectTasks: [] } as unknown as SamDocument;
async function render(patch = vi.fn()) {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<SignOffTab draft={draft} canEdit patch={patch} newTaskName="" setNewTaskName={() => {}} />));
  const use = () => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Use this');
  return { container, use, patch, unmount: () => act(() => root.unmount()) };
}

describe('Sign-off tab and the SOW total (#781)', () => {
  it('shows the total and fills the days only when "Use this" is pressed', async () => {
    const { container, use, patch, unmount } = await render();
    expect(container.textContent).toContain("The project's SOW totals 20 h (2.67 days).");
    expect(patch).not.toHaveBeenCalled();
    await act(async () => use()!.click());
    expect(patch).toHaveBeenCalledWith({ daysInBusinessHours: 2.67 });
    unmount();
  });

  it('offers nothing when the project has no SOW', async () => {
    answer = { state: 'None', totalHours: 2 };
    const { container, use, unmount } = await render();
    expect(container.textContent).not.toContain('SOW totals');
    expect(use()).toBeUndefined();
    unmount();
  });
});
