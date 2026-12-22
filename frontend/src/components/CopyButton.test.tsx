import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const showToast = vi.fn();
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
const { CopyButton } = await import('./CopyButton');

afterEach(() => {
  vi.unstubAllGlobals();
  showToast.mockClear();
});

async function click(writeText: () => Promise<void>) {
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  const container = document.createElement('div');
  const root = createRoot(container);
  act(() => root.render(<CopyButton value="CS0001" label="Copy case number" />));
  await act(async () => container.querySelector('button')!.click());
  act(() => root.unmount());
}

describe('CopyButton', () => {
  it('copies the value and says so', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    await click(writeText);
    expect(writeText).toHaveBeenCalledWith('CS0001');
    expect(showToast).toHaveBeenCalledWith('Copied CS0001');
  });

  it('shows an error when copying fails', async () => {
    await click(() => Promise.reject(new Error('denied')));
    expect(showToast).toHaveBeenCalledWith(expect.stringContaining('Could not copy'), 'error');
  });
});
