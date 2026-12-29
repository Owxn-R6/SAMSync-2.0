import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const showToast = vi.fn();
const download = vi.fn();
const confirm = vi.fn();
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin' }) }));
vi.mock('../utils/serverHealth', () => ({ downloadMonitorSetup: download }));
vi.mock('./confirmDialog', () => ({ confirmDialog: confirm }));
const { MonitorSetupButton } = await import('./MonitorSetupButton');

afterEach(() => vi.clearAllMocks());

async function click() {
  const container = document.createElement('div');
  const root = createRoot(container);
  act(() => root.render(<MonitorSetupButton serverId="s1" serverName="SC-01" />));
  await act(async () => container.querySelector('button')!.click());
  act(() => root.unmount());
}

describe('MonitorSetupButton', () => {
  it('does nothing until confirmed', async () => {
    confirm.mockResolvedValue(false);
    await click();
    expect(download).not.toHaveBeenCalled();
  });

  it('downloads the setup file once confirmed', async () => {
    confirm.mockResolvedValue(true);
    await click();
    expect(download).toHaveBeenCalledWith('s1', 'SC-01', 'Admin');
    expect(showToast).toHaveBeenCalledWith(expect.stringContaining('downloaded'));
  });

  it('shows why it failed', async () => {
    confirm.mockResolvedValue(true);
    download.mockRejectedValue(new Error('Only from live data.'));
    await click();
    expect(showToast).toHaveBeenCalledWith('Only from live data.', 'error');
  });
});
