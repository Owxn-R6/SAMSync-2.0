// @vitest-environment jsdom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { UnsubscribePage } from './UnsubscribePage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// Issue #138: the page a mailing list's unsubscribe link opens, with no sign-in
describe('UnsubscribePage', () => {
  let root: Root;
  let host: HTMLDivElement;

  const open = async (url: string) => {
    window.history.replaceState(null, '', url);
    host = document.body.appendChild(document.createElement('div'));
    await act(async () => {
      root = createRoot(host);
      root.render(<UnsubscribePage />);
    });
  };

  afterEach(() => {
    act(() => root.unmount());
    host.remove();
    vi.unstubAllGlobals();
  });

  it('takes the token out of the address bar and sends it with the address', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ message: 'Done.' }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    await open('/unsubscribe#t=l.abc.sig');
    expect(window.location.hash).toBe('');

    const input = host.querySelector<HTMLInputElement>('#unsubscribe-email')!;
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, 'person@example.test');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => {
      host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });

    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/unsubscribe');
    expect(JSON.parse(init.body as string)).toEqual({ token: 'l.abc.sig', email: 'person@example.test' });
    expect(host.querySelector('[role="status"]')!.textContent).toBe('Done.');
  });

  it('shows no form without a token', async () => {
    await open('/unsubscribe');
    expect(host.querySelector('form')).toBeNull();
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('incomplete');
  });
});
