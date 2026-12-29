// @vitest-environment jsdom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const role = {
  user: null as null | { email: string; mustChangePassword: boolean },
  login: vi.fn(),
  logout: vi.fn(),
  changePassword: vi.fn(),
  sessionExpired: false,
};
vi.mock('../auth/RoleContext', () => ({ useRole: () => role }));
vi.mock('../context/ThemeContext', () => ({ useTheme: () => ({ theme: 'light', toggleTheme: () => undefined }) }));
vi.mock('../routePrefetch', () => ({ prefetchAuthenticatedWorkspace: () => undefined }));

const { LoginPage } = await import('./LoginPage');

const SECRET = 'Sup3r-Secret-Passw0rd!';

let host: HTMLElement;
let root: Root;
const logs: unknown[] = [];
const render = () => act(async () => root.render(<LoginPage />));
const type = (id: string, value: string) => {
  const el = host.querySelector<HTMLInputElement>(`#${id}`)!;
  act(() => {
    Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')!.set!.call(el, value);
    el.dispatchEvent(new Event('input', { bubbles: true }));
  });
};
const submit = () =>
  act(async () => {
    host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  });
const alertText = () => host.querySelector('[role=alert]')?.textContent;
// A password must never reach the console or browser storage
const expectNoLeak = () => {
  expect(JSON.stringify(logs)).not.toContain(SECRET);
  expect(JSON.stringify([{ ...localStorage }, { ...sessionStorage }])).not.toContain(SECRET);
};

beforeEach(() => {
  for (const level of ['log', 'info', 'warn', 'error', 'debug'] as const)
    vi.spyOn(console, level).mockImplementation((...args: unknown[]) => void logs.push(args.map(String)));
  role.user = null;
  role.login.mockReset();
  role.changePassword.mockReset();
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});
afterEach(() => {
  act(() => root.unmount());
  host.remove();
  logs.length = 0;
  vi.restoreAllMocks();
});

describe('LoginPage', () => {
  it('signs in with the typed details and leaks nothing', async () => {
    role.login.mockResolvedValue({ mustChangePassword: false });
    await render();
    expect(host.querySelector('#login-password')!.getAttribute('type')).toBe('password');
    type('login-email', ' a@softcat.com ');
    type('login-password', SECRET);
    await submit();
    expect(role.login).toHaveBeenCalledWith('a@softcat.com', SECRET, false);
    expectNoLeak();
  });

  it('shows why sign-in failed', async () => {
    role.login.mockRejectedValue(new Error('Wrong email or password.'));
    await render();
    type('login-email', 'a@softcat.com');
    type('login-password', SECRET);
    await submit();
    expect(alertText()).toBe('Wrong email or password.');
    expectNoLeak();
  });

  it('checks a forced new password before sending it', async () => {
    role.user = { email: 'a@softcat.com', mustChangePassword: true };
    await render();
    type('current-password', 'temporary');
    type('new-password', 'short');
    type('confirm-password', 'short');
    await submit();
    expect(alertText()).toBeTruthy();
    type('new-password', SECRET);
    type('confirm-password', `${SECRET}x`);
    await submit();
    expect(alertText()).toBe('New password and confirmation do not match.');
    expect(role.changePassword).not.toHaveBeenCalled();
    type('confirm-password', SECRET);
    await submit();
    expect(role.changePassword).toHaveBeenCalledWith('temporary', SECRET);
    expectNoLeak();
  });
});
