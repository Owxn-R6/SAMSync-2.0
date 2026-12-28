import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { DocumentStudioPage } from './DocumentStudioPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(() => new Promise(() => undefined)) },
}));

const responses: Record<string, unknown> = {
  '/api/document-studio/variables': { variables: [], flags: [], collections: [], allLegacyFieldTags: [], allLegacySectionTags: [] },
  '/api/document-studio/accounts': { accounts: [] },
  '/api/document-studio/themes': { themes: [{ id: 'th1', name: 'House', primaryColor: '#123456', isDefault: true, description: '' }] },
  '/api/document-studio/assets': { assets: [] },
  '/api/document-studio/sections': { sections: [{ id: 'l1', sectionKey: 'lib', moduleKey: 'Mod', variant: 'Shared', title: 'Library One', description: '', blocks: [] }] },
  '/api/document-studio/templates': {
    templates: [{
      id: 't1', templateKey: 'k', name: 'Health Pack', documentType: 'Custom', targetApp: 'samsync', description: '',
      themeId: null, version: 2, status: 'Draft', isDefault: false,
      schema: { sections: [{ id: 's1', sectionKey: 'a', moduleKey: 'Cover', title: 'Cover Section', pageBreakBefore: false, includeInToc: false, blocks: [] }] },
    }],
  },
  '/api/document-studio/history': { snapshots: [], generatedFiles: [] },
};

describe('DocumentStudioPage', () => {
  it('loads the catalog and renders every tab', async () => {
    vi.mocked(adminApi.get).mockImplementation((path: string) => Promise.resolve(responses[path]) as never);
    const el = document.createElement('div');
    const root = createRoot(el);
    await act(async () => root.render(<MemoryRouter><DocumentStudioPage onToast={() => undefined} /></MemoryRouter>));

    expect(el.textContent).toContain('Health Pack (v2 · Draft)');
    expect(el.textContent).toContain('Cover Section');
    expect(el.textContent).toContain('Live A4 Split-Screen Preview');

    const tab = (label: string) => [...el.querySelectorAll('[role=tab]')].find((b) => b.textContent?.includes(label)) as HTMLElement;
    await act(async () => tab('Reusable Section Library').click());
    expect(el.textContent).toContain('Library One');
    await act(async () => tab('Brand Themes').click());
    expect((el.querySelector('input[aria-label="Theme Name"]') as HTMLInputElement).value).toBe('House');
    await act(async () => tab('Generated Artifacts').click());
    expect(el.textContent).toContain('No document snapshots recorded yet.');

    await act(async () => tab('Templates Visual Composer').click());
    // Archive sits in the More menu, away from Publish
    const menu = el.querySelector('.toolbar-menu') as HTMLDetailsElement;
    expect(menu.querySelector('.toolbar-menu-list')?.textContent).toContain('Archive template');
    menu.open = true;
    const newBtn = Array.from(menu.querySelectorAll('button')).find((b) => b.textContent === 'New Template') as HTMLElement;
    await act(async () => newBtn.click());
    expect(menu.open).toBe(false);
    expect(el.textContent).toContain('Create Document Template');
    act(() => root.unmount());
  });
});
