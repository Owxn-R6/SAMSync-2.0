import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { UsersPage } from './UsersPage';
import { chooseOption } from '../components/chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const user = (over: object) => ({
  id: 'u1', fullName: 'Ann Lee', email: 'ann@example.test', role: 'Consultant', teamName: '', subRole: '', specialties: '', serviceNowId: '',
  isActive: true, canBeAssigned: true, mustChangePassword: false, lastLoginAt: null, lockedUntil: null, createdAt: '', updatedAt: '', ...over,
});

let root: Root;
let puts: unknown[];
let deletes: unknown[];

function serve(users: object[], handover?: object) {
  puts = [];
  deletes = [];
  vi.stubGlobal('fetch', vi.fn((path: string, init: RequestInit = {}) => {
    if (init.method === 'PUT') puts.push(JSON.parse(init.body as string));
    if (init.method === 'DELETE') deletes.push(JSON.parse(init.body as string));
    const body = path.includes('/handover') ? handover : path.endsWith('/access-requests') ? { requests: [] } : path.endsWith('/api/users') ? users : [];
    return Promise.resolve(new Response(JSON.stringify(body), { status: 200 }));
  }));
}

afterEach(() => {
  act(() => root?.unmount());
  vi.unstubAllGlobals();
  document.body.innerHTML = '';
});

describe('Can be assigned to (issue #486)', () => {
  it('marks people who are not assignable and saves the tick', async () => {
    serve([user({}), user({ id: 'u2', fullName: 'Bob Day', email: 'bob@example.test', canBeAssigned: false })]);
    const host = document.createElement('div');
    document.body.appendChild(host);
    root = createRoot(host);
    await act(async () => root.render(<MemoryRouter><UsersPage currentUserId="admin" onToast={() => {}} onRequestsChanged={async () => {}} /></MemoryRouter>));

    const rows = [...host.querySelectorAll('tbody tr')];
    expect(rows.find((r) => r.textContent?.includes('Bob Day'))?.textContent).toContain('Not assignable');
    expect(rows.find((r) => r.textContent?.includes('Ann Lee'))?.textContent).not.toContain('Not assignable');

    const edit = rows.find((r) => r.textContent?.includes('Ann Lee'))!.querySelector<HTMLButtonElement>('button[title="Edit user"]')!;
    await act(async () => edit.click());
    const tick = [...host.querySelectorAll('label')].find((l) => l.textContent?.includes('Can be assigned to'))!.querySelector('input')!;
    expect(tick.checked).toBe(true);
    await act(async () => tick.click());
    await act(async () => [...host.querySelectorAll('button')].find((b) => b.textContent === 'Save Changes')!.click());
    expect(puts).toEqual([expect.objectContaining({ canBeAssigned: false })]);
  });
});

describe('Team move', () => {
  it('asks who takes the open work, only from people who can, and saves the choices with the new team', async () => {
    serve([user({ teamName: 'SAM Technical' })], {
      items: [
        { type: 'project', id: 'p1', kind: 'projects', label: 'Project: Alpha', canKeep: false },
        { type: 'renewal', id: 'r1', kind: 'renewals', label: 'Renewal: Beta', canKeep: true },
      ],
      people: [
        { id: 'u2', fullName: 'Bob Day', kinds: ['projects', 'renewals'] },
        { id: 'u3', fullName: 'Cat Fox', kinds: ['renewals'] },
      ],
    });
    const host = document.createElement('div');
    document.body.appendChild(host);
    root = createRoot(host);
    await act(async () => root.render(<MemoryRouter><UsersPage currentUserId="admin" onToast={() => {}} onRequestsChanged={async () => {}} /></MemoryRouter>));
    await act(async () => host.querySelector<HTMLButtonElement>('button[title="Edit user"]')!.click());
    await chooseOption(host.querySelector<HTMLElement>('#user-team')!, 'Delivery');
    const button = (text: string) => [...host.querySelectorAll('button')].find((b) => b.textContent === text)!;
    await act(async () => button('Save Changes').click());

    expect(puts).toEqual([]);
    expect(host.textContent).toContain('Project: Alpha');
    expect(button('Move and hand over').disabled).toBe(true);
    await chooseOption(host.querySelector<HTMLElement>('[id="project:p1"]')!, 'u2');
    await act(async () => button('Move and hand over').click());

    expect(puts).toEqual([expect.objectContaining({ teamName: 'Delivery', handovers: [{ type: 'project', id: 'p1', toUserId: 'u2' }] })]);
  });
});


describe('Leaving (issue #782)', () => {
  const work = {
    items: [
      { type: 'project', id: 'p1', kind: 'projects', label: 'Project: Alpha', canKeep: false, canLeave: true },
      { type: 'renewal', id: 'r1', kind: 'renewals', label: 'Renewal: Beta', canKeep: false, canLeave: true },
    ],
    people: [{ id: 'u2', fullName: 'Bob Day', kinds: ['projects', 'renewals'] }],
  };
  const open = async () => {
    serve([user({ teamName: 'SAM Technical' })], work);
    const host = document.createElement('div');
    document.body.appendChild(host);
    root = createRoot(host);
    await act(async () => root.render(<MemoryRouter><UsersPage currentUserId="admin" onToast={() => {}} onRequestsChanged={async () => {}} /></MemoryRouter>));
    const button = (text: string) => [...host.querySelectorAll('button')].find((b) => b.textContent === text)!;
    const blank = (id: string) => host.querySelector<HTMLInputElement>(`[id="${id}"]`)!.value;
    return { host, button, blank };
  };

  it('offers the handover when switching an account off, and nothing has to be chosen', async () => {
    const { host, button, blank } = await open();
    await act(async () => host.querySelector<HTMLButtonElement>('button[title="Edit user"]')!.click());
    const active = [...host.querySelectorAll('input[type="checkbox"]')].find((i) => i.parentElement!.textContent?.includes('Account active')) as HTMLInputElement;
    await act(async () => active.click());
    await act(async () => button('Save Changes').click());

    expect(puts).toEqual([]);
    expect([blank('project:p1'), blank('renewal:r1')]).toEqual(['Leave and flag', 'Leave with Ann Lee']);
    expect(button('Switch off').disabled).toBe(false);
    await act(async () => button('Switch off').click());
    expect(puts).toEqual([expect.objectContaining({ isActive: false, handovers: [] })]);
  });

  it('offers it when archiving, and sends the choices with the delete', async () => {
    const { host, button, blank } = await open();
    await act(async () => host.querySelector<HTMLButtonElement>('button[title="Archive user"]')!.click());
    expect(deletes).toEqual([]);
    expect(blank('project:p1')).toBe('Leave and flag');
    await chooseOption(host.querySelector<HTMLElement>('[id="renewal:r1"]')!, 'u2');
    await act(async () => button('Archive').click());
    expect(deletes).toEqual([{ handovers: [{ type: 'renewal', id: 'r1', toUserId: 'u2' }] }]);
  });
});
