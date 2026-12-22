import { afterEach, expect, test, vi } from 'vitest';
import { adminApi } from './adminApi';

// Admin.Api refuses a POST, PUT, PATCH or DELETE without X-Requested-With: SamSync.
afterEach(() => vi.unstubAllGlobals());

test('every request carries the CSRF header', async () => {
  const fetch = vi.fn(async () => new Response('{}'));
  vi.stubGlobal('fetch', fetch);

  await adminApi.post('/api/a', {});
  await adminApi.put('/api/a', {});
  await adminApi.del('/api/a');
  await adminApi.postFormData('/api/a', new FormData());
  await adminApi.postBlob('/api/a');

  expect(fetch).toHaveBeenCalledTimes(5);
  for (const [, init] of fetch.mock.calls as unknown as [string, RequestInit][]) {
    expect(init.headers).toMatchObject({ 'X-Requested-With': 'SamSync' });
  }
});
