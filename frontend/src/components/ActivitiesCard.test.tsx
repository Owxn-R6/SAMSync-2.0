import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const row = { id: 'x1', accountId: 'a1', type: 'QBR', date: '2026-05-01', attendees: 'Jo', summary: 'Quarterly review', outcome: '', followUpDone: false, authorName: 'Sam', canEdit: false };
vi.mock('../api/client', () => ({ apiJson: vi.fn(async () => [row, { ...row, id: 'x2', type: 'Call', canEdit: true }]) }));
let role = 'Consultant';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ currentUserName: 'Sam', role }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({ users: [{ id: 'u-sam', fullName: 'Sam', isActive: true }, { id: 'u-jo', fullName: 'Jo', isActive: true }] }),
}));

const { ActivitiesCard } = await import('./ActivitiesCard');

describe('ActivitiesCard', () => {
  it('lists activities, with edit and delete only where allowed', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite />));

    expect(container.textContent).toContain('Quarterly review');
    expect(container.textContent).toContain('Log activity');
    expect(container.querySelector('[aria-label="Edit QBR on 2026-05-01"]')).toBeNull();
    expect(container.querySelector('[aria-label="Edit Call on 2026-05-01"]')).not.toBeNull();
    expect(container.querySelector('[aria-label="Delete Call on 2026-05-01"]')).not.toBeNull();
    act(() => root.unmount());
  });

  it('lets CJT edit but never delete', async () => {
    role = 'CJT';
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite />));
    expect(container.querySelector('[aria-label="Edit Call on 2026-05-01"]')).not.toBeNull();
    expect(container.querySelector('[aria-label="Delete Call on 2026-05-01"]')).toBeNull();
    act(() => root.unmount());
  });

  // Issue #486: the follow-up owner is picked from the users, starting with whoever logs it
  it('starts the follow-up owner as the person logging it, picked from the users', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite />));
    const log = [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('Log activity'))!;
    await act(async () => log.click());
    const owner = container.querySelector<HTMLSelectElement>('#act-owner')!;
    expect(owner.value).toBe('u-sam');
    expect([...owner.options].map((o) => o.text)).toEqual(['Nobody', 'Jo', 'Sam']);
    act(() => root.unmount());
  });
});
