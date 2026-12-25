// @vitest-environment jsdom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ImpersonatePage } from './ImpersonatePage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// The admin console's impersonation link: the one-time token comes in the #fragment and is posted, never put in a query
describe('ImpersonatePage', () => {
  let root: Root;
  let host: HTMLDivElement;

  const open = async (url: string) => {
    window.history.replaceState(null, '', url);
    host = document.body.appendChild(document.createElement('div'));
    await act(async () => {
      root = createRoot(host);
      root.render(<ImpersonatePage />);
    });
  };

  afterEach(() => {
    act(() => root.unmount());
    host.remove();
    vi.unstubAllGlobals();
  });

  it('takes the token out of the address bar and posts it once', async () => {
    const fetchMock = vi.fn<(url: string, init?: RequestInit) => Promise<Response>>(
      async () =>
        new Response(JSON.stringify({ error: 'Impersonation handoff token has already been used or expired.' }), { status: 401 }),
    );
    vi.stubGlobal('fetch', fetchMock);
    await open('/impersonate#token=abc.sig');

    expect(window.location.hash).toBe('');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe('/api/auth/impersonate/consume');
    expect(init?.method).toBe('POST');
    expect(JSON.parse(String(init?.body))).toEqual({ token: 'abc.sig' });
    expect((init?.headers as Record<string, string>)['X-Requested-With']).toBe('SamSync');
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('already been used');
  });

  it('says the link is incomplete, and sends nothing, without a token', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);
    await open('/impersonate');

    expect(fetchMock).not.toHaveBeenCalled();
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('incomplete');
  });
});
