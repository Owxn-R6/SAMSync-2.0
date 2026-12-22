// @vitest-environment jsdom
import { afterEach, expect, test, vi } from 'vitest';
import { adminApi } from './adminApi';

afterEach(() => vi.unstubAllGlobals());

test('a network failure or a gateway page comes back as a readable error', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new TypeError('Failed to fetch'))));
  await expect(adminApi.post('/api/a', {})).rejects.toMatchObject({ status: 0, message: expect.stringContaining("Couldn't reach") });

  vi.stubGlobal('fetch', vi.fn(async () => new Response('<html>', { status: 502 })));
  await expect(adminApi.get('/api/a')).rejects.toMatchObject({ status: 502, message: expect.stringContaining('had a problem') });
});

test('an expired session is announced, a failed sign-in is not', async () => {
  const seen = vi.fn();
  window.addEventListener('samsync:unauthorized', seen);
  vi.stubGlobal('fetch', vi.fn(async () => new Response('', { status: 401 })));

  await expect(adminApi.post('/api/auth/login', {})).rejects.toThrow();
  expect(seen).not.toHaveBeenCalled();
  await expect(adminApi.get('/api/users')).rejects.toThrow();
  expect(seen).toHaveBeenCalledTimes(1);
  window.removeEventListener('samsync:unauthorized', seen);
});
