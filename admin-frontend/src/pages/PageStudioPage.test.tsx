import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { PageStudioPage } from './PageStudioPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() },
}));

const flush = () => act(async () => { await Promise.resolve(); await Promise.resolve(); });

describe('PageStudioPage', () => {
  afterEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = '';
  });

  it('adds a preset chart widget and saves layoutJson to /api/pages/overrides', async () => {
    vi.mocked(adminApi.get).mockResolvedValue({
      appKey: 'samsync',
      builtInRoutes: [
        { routePath: '/', defaultTitle: 'Home', defaultDescription: 'Dashboard' },
        { routePath: '/estate-health', defaultTitle: 'Estate Health', defaultDescription: 'SLM & Atlas' },
      ],
      overrides: {},
      customPages: [],
    } as never);
    vi.mocked(adminApi.put).mockResolvedValue({} as never);

    const onToast = vi.fn();
    const host = document.createElement('div');
    document.body.appendChild(host);
    const root = createRoot(host);

    await act(async () => {
      root.render(<PageStudioPage onToast={onToast} />);
    });
    await flush();

    // Add Platform Mix Donut preset
    const presetBtn = [...host.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Platform Mix Donut')
    );
    expect(presetBtn).toBeTruthy();
    await act(async () => {
      presetBtn!.click();
    });

    // Submit Save Override form
    const saveBtn = [...host.querySelectorAll('button[type="submit"]')].find((b) =>
      b.textContent?.includes('Save Override')
    ) as HTMLButtonElement | undefined;
    expect(saveBtn).toBeTruthy();
    await act(async () => {
      saveBtn!.click();
    });
    await flush();

    expect(adminApi.put).toHaveBeenCalledWith(
      '/api/pages/overrides',
      expect.objectContaining({
        appKey: 'samsync',
        routePath: '/',
        layoutJson: expect.any(String),
      })
    );
    const payload = vi.mocked(adminApi.put).mock.calls[0][1] as { layoutJson: string };
    const parsed = JSON.parse(payload.layoutJson) as { widgets: Array<{ title: string; visualType: string }> };
    expect(parsed.widgets).toHaveLength(1);
    expect(parsed.widgets[0].visualType).toBe('donut');
    expect(parsed.widgets[0].title).toBe('Customers by Platform');

    await act(async () => {
      root.unmount();
    });
  });
});
