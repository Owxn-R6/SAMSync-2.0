import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { UsersPage } from './UsersPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const user = (over: object) => ({
  id: 'u1', fullName: 'Ann Lee', email: 'ann@example.test', role: 'Consultant', teamName: '', subRole: '', specialties: '', serviceNowId: '',
  isActive: true, canBeAssigned: true, mustChangePassword: false, lastLoginAt: null, lockedUntil: null, createdAt: '', updatedAt: '', ...over,
});

let root: Root;
let puts: unknown[];

function serve(users: object[]) {
  puts = [];
  vi.stubGlobal('fetch', vi.fn((path: string, init: RequestInit = {}) => {
    if (init.method === 'PUT') puts.push(JSON.parse(init.body as string));
    const body = path.endsWith('/access-requests') ? { requests: [] } : path.endsWith('/api/users') ? users : [];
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
