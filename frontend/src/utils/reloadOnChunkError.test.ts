import { expect, it, vi } from 'vitest';
import { reloadOnChunkError } from './reloadOnChunkError';

it('reloads once for a chunk that has gone, and not again straight after', () => {
  window.sessionStorage.clear();
  const reload = vi.fn();
  const stop = reloadOnChunkError(reload);
  window.dispatchEvent(new Event('vite:preloadError'));
  window.dispatchEvent(new Event('vite:preloadError'));
  stop();
  expect(reload).toHaveBeenCalledTimes(1);
});
