// @vitest-environment jsdom
import { act, type ReactElement } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi, ApiError } from '../api/adminApi';
import { ChangeTemporaryPasswordPage } from './ChangeTemporaryPasswordPage';
import { LoginPage } from './LoginPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { post: vi.fn() },
}));

const SECRET = 'Sup3r-Secret-Passw0rd!';

let host: HTMLElement;
let root: Root;
const logs: unknown[] = [];
const render = (page: ReactElement) => act(async () => root.render(page));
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
  vi.mocked(adminApi.post).mockReset();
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
  const signIn = async (onLoggedIn: () => Promise<void>) => {
    await render(<LoginPage onLoggedIn={onLoggedIn} />);
    expect(host.querySelector('#login-password')!.getAttribute('type')).toBe('password');
    type('login-email', 'a@softcat.com');
    type('login-password', SECRET);
    await submit();
  };

  it('signs in with the typed details and leaks nothing', async () => {
    const onLoggedIn = vi.fn(async () => undefined);
    await signIn(onLoggedIn);
    expect(adminApi.post).toHaveBeenCalledWith('/api/auth/login', { email: 'a@softcat.com', password: SECRET, rememberMe: false });
    expect(onLoggedIn).toHaveBeenCalled();
    expectNoLeak();
  });

  it('shows why sign-in failed and stays signed out', async () => {
    vi.mocked(adminApi.post).mockRejectedValue(new ApiError(401, 'Wrong email or password.'));
    const onLoggedIn = vi.fn(async () => undefined);
    await signIn(onLoggedIn);
    expect(alertText()).toBe('Wrong email or password.');
    expect(onLoggedIn).not.toHaveBeenCalled();
    expectNoLeak();
  });
});

describe('ChangeTemporaryPasswordPage', () => {
  const fill = (current: string, next: string, again: string) => {
    type('temp-current', current);
    type('temp-new', next);
    type('temp-again', again);
    return submit();
  };
  const page = (onChanged = vi.fn(async () => undefined)) =>
    render(<ChangeTemporaryPasswordPage email="a@softcat.com" onChanged={onChanged} onLogout={async () => undefined} />);

  it('refuses a mismatch or the temporary password again', async () => {
    await page();
    await fill('temporary', SECRET, `${SECRET}x`);
    expect(alertText()).toBe("Those two new passwords don't match.");
    await fill(SECRET, SECRET, SECRET);
    expect(alertText()).toBe('Choose a different password from the temporary one.');
    expect(adminApi.post).not.toHaveBeenCalled();
    expectNoLeak();
  });

  it('saves the new password, or says why not', async () => {
    const onChanged = vi.fn(async () => undefined);
    vi.mocked(adminApi.post).mockRejectedValueOnce(new ApiError(400, 'Too common.'));
    await page(onChanged);
    await fill('temporary', SECRET, SECRET);
    expect(alertText()).toBe('Too common.');
    expect(onChanged).not.toHaveBeenCalled();
    await submit();
    expect(adminApi.post).toHaveBeenLastCalledWith('/api/auth/change-password', { currentPassword: 'temporary', newPassword: SECRET });
    expect(onChanged).toHaveBeenCalled();
    expectNoLeak();
  });
});
