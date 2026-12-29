import { act } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../../api/adminApi';
import { DocumentTemplateSchema } from '../../types';
import { renderHook } from './renderHookForTest';
import { useLivePreview } from './useLivePreview';

vi.mock('../../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api/adminApi')>()),
  adminApi: { post: vi.fn(), postBlob: vi.fn() },
}));

const schema = { pageSettings: {}, sections: [], customFields: [] } as unknown as DocumentTemplateSchema;
const input = (extra: Partial<Parameters<typeof useLivePreview>[0]> = {}) => ({
  templateId: 't1',
  templateKey: 'key',
  schema,
  themeId: '',
  targetApp: 'orbit',
  enabled: true,
  onToast: vi.fn(),
  ...extra,
});

beforeEach(() => {
  vi.useFakeTimers();
  vi.mocked(adminApi.post).mockResolvedValue({ combinedPreviewHtml: '<p>doc</p>', tocEntries: [{ id: 'x', index: 1, title: 'A' }] });
});
afterEach(() => {
  vi.useRealTimers();
  vi.clearAllMocks();
});

describe('useLivePreview', () => {
  it('renders the preview 350 ms after the draft changes', async () => {
    const { result } = renderHook(useLivePreview, input());
    expect(adminApi.post).not.toHaveBeenCalled();
    await act(() => vi.advanceTimersByTimeAsync(350));
    expect(adminApi.post).toHaveBeenCalledWith('/api/document-studio/templates/t1/preview', {
      schema,
      themeId: null,
      accountId: null,
      sourceApp: 'orbit',
    });
    expect(result.current.previewHtml).toBe('<p>doc</p>');
    expect(result.current.previewToc).toHaveLength(1);
  });

  it('collapses quick edits into one render', async () => {
    const view = renderHook(useLivePreview, input());
    await act(() => vi.advanceTimersByTimeAsync(200));
    view.rerender(input({ schema: { ...schema } }));
    await act(() => vi.advanceTimersByTimeAsync(200));
    expect(adminApi.post).not.toHaveBeenCalled();
    await act(() => vi.advanceTimersByTimeAsync(150));
    expect(adminApi.post).toHaveBeenCalledTimes(1);
  });

  it('does nothing while disabled or with no template', async () => {
    const disabled = renderHook(useLivePreview, input({ enabled: false }));
    renderHook(useLivePreview, input({ templateId: '' }));
    await act(() => vi.advanceTimersByTimeAsync(1000));
    expect(adminApi.post).not.toHaveBeenCalled();
    // Switched on, the same hook does render, so only the switch was stopping it
    disabled.rerender(input());
    await act(() => vi.advanceTimersByTimeAsync(350));
    expect(adminApi.post).toHaveBeenCalledTimes(1);
  });

  it('sends shared templates to the samsync renderer', async () => {
    renderHook(useLivePreview, input({ targetApp: 'shared', themeId: 'th1' }));
    await act(() => vi.advanceTimersByTimeAsync(350));
    expect(adminApi.post).toHaveBeenCalledWith(
      expect.any(String),
      expect.objectContaining({ sourceApp: 'samsync', themeId: 'th1' })
    );
  });
});
