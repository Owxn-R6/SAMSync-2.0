import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, expect, it, vi } from 'vitest';
import { ApiError, apiJson } from './client';
import { checkConnection, useApiDown, useReconnectCount } from './connection';
import { ToastProvider } from '../context/ToastProvider';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
afterEach(() => vi.unstubAllGlobals());

const offline = () => Promise.reject(new TypeError('Failed to fetch'));

it('turns a network failure or a gateway page into a readable message', async () => {
  vi.stubGlobal('fetch', vi.fn(offline));
  await expect(apiJson('/x', 'Admin')).rejects.toMatchObject({ status: 0, message: expect.stringContaining("Couldn't reach") });

  vi.stubGlobal('fetch', vi.fn(async () => new Response('<html>', { status: 502 })));
  await expect(apiJson('/x', 'Admin')).rejects.toMatchObject({ status: 502, message: expect.stringContaining('had a problem') });
});

it('announces an expired session', async () => {
  const seen = vi.fn();
  window.addEventListener('samsync:unauthorized', seen);
  vi.stubGlobal('fetch', vi.fn(async () => new Response('', { status: 401 })));
  await expect(apiJson('/x', 'Admin')).rejects.toMatchObject({ status: 401 });
  expect(seen).toHaveBeenCalled();
  window.removeEventListener('samsync:unauthorized', seen);
});

it('notices the API going down and coming back', async () => {
  let state = { down: false, reconnects: 0 };
  const Probe: React.FC = () => {
    state = { down: useApiDown(), reconnects: useReconnectCount() };
    return null;
  };
  const root = createRoot(document.createElement('div'));
  await act(async () => root.render(<Probe />));
  await act(() => checkConnection()); // lets any check left over from above finish
  const before = state.reconnects;

  vi.stubGlobal('fetch', vi.fn(offline));
  await act(() => checkConnection());
  expect(state.down).toBe(true);

  vi.stubGlobal('fetch', vi.fn(async () => new Response('{}')));
  await act(() => checkConnection());
  expect(state).toEqual({ down: false, reconnects: before + 1 });
  act(() => root.unmount());
});

it('shows a message for an API error no page caught', async () => {
  const host = document.createElement('div');
  const root = createRoot(host);
  await act(async () => root.render(<ToastProvider>page</ToastProvider>));

  const event = Object.assign(new Event('unhandledrejection', { cancelable: true }), {
    reason: new ApiError('Not saved, try again', 0),
  });
  act(() => void window.dispatchEvent(event));

  expect(host.textContent).toContain('Not saved, try again');
  act(() => root.unmount());
});
