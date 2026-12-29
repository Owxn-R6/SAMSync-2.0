import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const row = { id: 'x1', accountId: 'a1', type: 'QBR', date: '2026-05-01', attendees: 'Jo', summary: 'Quarterly review', outcome: '', followUpDone: false, authorName: 'Sam', canEdit: false };
vi.mock('../api/client', () => ({
  apiJson: vi.fn(async () => [row, { ...row, id: 'x2', type: 'Call', canEdit: true, contactIds: ['c1'] }]),
  // Issue #488: the admin-edited list, where Call is retired
  fetchWithFallback: vi.fn(async () => ({ data: { ActivityType: ['Lunch', 'Meeting'] }, fromApi: true })),
}));
let role = 'Consultant';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ currentUserName: 'Sam', role }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    users: [{ id: 'u-sam', fullName: 'Sam', isActive: true }, { id: 'u-jo', fullName: 'Jo', isActive: true }],
    contacts: [{ id: 'c1', accountId: 'a1', fullName: 'Chris Champion' }, { id: 'c2', accountId: 'a2', fullName: 'Other Customer' }],
  }),
}));

const { ActivitiesCard } = await import('./ActivitiesCard');
const { apiJson } = await import('../api/client');
const { chosenValue, optionValues } = await import('./chooseOption');
const { setOrbitSite } = await import('./orbitLink');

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

  it('links the summary ORBIT wrote back to the customer in ORBIT, and only that one (issue #533)', async () => {
    const id = '3f2504e0-4f89-11d3-9a0c-0305e82c3301';
    vi.mocked(apiJson).mockResolvedValueOnce([
      { ...row, id: 'o1', type: 'Review pack', summary: 'Technical health review pack made in ORBIT (version 1)', sourceApp: 'orbit' },
      { ...row, id: 'x3', sourceApp: 'samsync' },
    ]);
    setOrbitSite('https://orbit.example/northstar/index.html');
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId={id} canWrite />));
    const links = [...container.querySelectorAll('a')].filter((a) => a.textContent === 'Open in ORBIT');
    expect(links.map((a) => a.getAttribute('href'))).toEqual([`https://orbit.example/northstar/index.html#account=${id}`]);
    act(() => root.unmount());
    setOrbitSite(null);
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

  it('offers the activity types admins set, keeping a retired type on the activity that has it (issue #488)', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite />));
    const types = () => optionValues(container.querySelector('#act-type')!.closest('.combobox')!);

    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('Log activity'))!.click());
    expect(types()).toEqual(['Lunch', 'Meeting']);
    expect(chosenValue(container.querySelector('#act-type')!.closest('.combobox')!)).toBe('Lunch');

    await act(async () => (container.querySelector('[aria-label="Edit Call on 2026-05-01"]') as HTMLButtonElement).click());
    expect(types()).toEqual(['Lunch', 'Meeting', 'Call']);
    act(() => root.unmount());
  });

  // Issue #486: the follow-up owner is picked from the users, starting with whoever logs it
  it('starts the follow-up owner as the person logging it, picked from the users', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite />));
    const log = [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('Log activity'))!;
    await act(async () => log.click());
    const owner = container.querySelector('#act-owner')!;
    expect(chosenValue(owner)).toBe('u-sam');
    expect([...owner.closest('.combobox')!.querySelectorAll('[role="option"]')].map((o) => o.textContent)).toEqual(['Nobody', 'Jo', 'Sam']);
    act(() => root.unmount());
  });

  // Issue #180: who it was with sets each contact's last spoke to; only this account's contacts are offered
  it('saves the contacts it was with and shows them on the activity', async () => {
    role = 'Consultant';
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite />));
    expect(container.textContent).toContain('Spoke to: Chris Champion');

    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('Log activity'))!.click());
    const boxes = [...container.querySelectorAll('fieldset label')];
    expect(boxes.map((l) => l.textContent)).toEqual(['Chris Champion']);
    await act(async () => boxes[0].querySelector('input')!.click());
    const summary = container.querySelector('#act-summary') as HTMLTextAreaElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(summary, 'Call');
      summary.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    const post = vi.mocked(apiJson).mock.calls.find(([path, , init]) => path === '/activities' && (init as { method?: string })?.method === 'POST');
    expect((post![2] as { body: { contactIds: string[] } }).body.contactIds).toEqual(['c1']);
    act(() => root.unmount());
  });

  // Issue #663: the same form on its own, for the dialog opened from a case, a project or Ctrl K
  it('shows only the form in a dialog, saves what it was logged from, then closes', async () => {
    vi.mocked(apiJson).mockClear();
    const onDone = vi.fn();
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<ActivitiesCard accountId="a1" canWrite link={{ caseId: 'c9' }} onDone={onDone} />));
    expect(container.textContent).not.toContain('Quarterly review');
    expect(apiJson).not.toHaveBeenCalled();
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(apiJson).toHaveBeenCalledTimes(1);
    expect(vi.mocked(apiJson).mock.calls[0][2]).toMatchObject({ method: 'POST', body: { accountId: 'a1', caseId: 'c9' } });
    expect(onDone).toHaveBeenCalled();
    act(() => root.unmount());
  });
});
