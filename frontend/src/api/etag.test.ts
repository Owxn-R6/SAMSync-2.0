import { afterEach, describe, expect, it, vi } from 'vitest';
import { EtagCache, fetchWithFallback } from './client';

describe('conditional reload', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('sends the last ETag and reuses the data on 304', async () => {
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(new Response('[1]', { headers: { ETag: 'W/"a"' } }))
      .mockResolvedValueOnce(new Response(null, { status: 304 }));
    vi.stubGlobal('fetch', fetch);
    const cache: EtagCache = new Map();

    const first = await fetchWithFallback<number[]>('/x', 'Admin', [], cache);
    const second = await fetchWithFallback<number[]>('/x', 'Admin', [], cache);

    expect(fetch.mock.calls[1][1].headers['If-None-Match']).toBe('W/"a"');
    expect(second).toEqual({ data: first.data, fromApi: true });
  });
});
