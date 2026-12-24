// @vitest-environment jsdom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SetPasswordPage } from './SetPasswordPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// Issue #148: the page a set-your-password or reset link opens
describe('SetPasswordPage', () => {
  let root: Root;
  let host: HTMLDivElement;

  const open = async (url: string) => {
    window.history.replaceState(null, '', url);
    host = document.body.appendChild(document.createElement('div'));
    await act(async () => {
      root = createRoot(host);
      root.render(<SetPasswordPage />);
    });
  };

  const type = (id: string, value: string) => {
    const input = host.querySelector<HTMLInputElement>(`#${id}`)!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  const submit = async () => {
    await act(async () => {
      host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  };

  afterEach(() => {
    act(() => root.unmount());
    host.remove();
    vi.unstubAllGlobals();
  });

  it('takes the token out of the address bar and sends it with the new password', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ passwordSet: true }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    await open('/set-password#token=abc123');
    expect(window.location.hash).toBe('');
    expect(window.location.pathname).toBe('/set-password');

    type('set-password', 'Brand-New-Pass-42!');
    type('set-password-confirm', 'Brand-New-Pass-42!');
    await submit();

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/auth/set-password');
    expect(JSON.parse(init.body as string)).toEqual({ token: 'abc123', newPassword: 'Brand-New-Pass-42!' });
    expect(host.textContent).toContain('Your password is saved');
  });

  it('checks the password rules and the second box before sending anything', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);
    await open('/set-password#token=abc123');

    type('set-password', 'short');
    type('set-password-confirm', 'short');
    await submit();
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('Your password needs');

    type('set-password', 'Brand-New-Pass-42!');
    type('set-password-confirm', 'Brand-New-Pass-43!');
    await submit();
    expect(host.querySelector('[role="alert"]')!.textContent).toContain("don't match");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('says plainly when the link has expired or was used', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response(JSON.stringify({ error: 'This link has expired or has already been used. Ask for a new one.' }), { status: 400 }))
    );
    await open('/set-password#token=old');
    type('set-password', 'Brand-New-Pass-42!');
    type('set-password-confirm', 'Brand-New-Pass-42!');
    await submit();
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('expired or has already been used');
  });

  it('shows no form without a token', async () => {
    await open('/set-password');
    expect(host.querySelector('form')).toBeNull();
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('incomplete');
  });
});
