import { afterEach, describe, expect, it, vi } from 'vitest';
import { copyText } from './copyText';

afterEach(() => vi.unstubAllGlobals());

describe('copyText', () => {
  it('confirms only after the write succeeds', async () => {
    const onToast = vi.fn();
    vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn().mockResolvedValue(undefined) } });
    await copyText('abc', onToast, 'Copied');
    expect(onToast).toHaveBeenCalledWith('Copied');
  });

  it.each([{}, { clipboard: { writeText: () => Promise.reject(new Error('denied')) } }])(
    'reports an error when it cannot copy',
    async (nav) => {
      const onToast = vi.fn();
      vi.stubGlobal('navigator', nav);
      await copyText('abc', onToast, 'Copied');
      expect(onToast).toHaveBeenCalledWith(expect.stringContaining('Could not copy'), 'error');
    },
  );
});
