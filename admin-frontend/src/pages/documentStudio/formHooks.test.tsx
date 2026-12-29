import { act, useState } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../../api/adminApi';
import { DocumentAssetItem, DocumentSectionLibraryItem, DocumentThemeItem } from '../../types';
import { renderHook } from './renderHookForTest';
import { assetFileError, formatBytes, MAX_ASSET_BYTES } from './studioModel';
import { useAssetUpload } from './useAssetUpload';
import { useSectionLibrary } from './useSectionLibrary';
import { useThemeForm } from './useThemeForm';

const confirm = vi.hoisted(() => vi.fn<(o: { title: string; message?: string }) => Promise<boolean>>());
vi.mock('../../utils/confirmDialog', () => ({ confirmDialog: confirm }));

vi.mock('../../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn(), postFormData: vi.fn() },
}));

const submit = { preventDefault: () => undefined } as never;
const file = (name: string, type: string, size = 10) => {
  const f = new File(['x'], name, { type });
  Object.defineProperty(f, 'size', { value: size });
  return f;
};

beforeEach(() => vi.clearAllMocks());

describe('assetFileError', () => {
  it('rejects SVG, non-raster and oversized files', () => {
    expect(assetFileError(file('logo.svg', 'image/svg+xml'))).toMatch(/SVG/);
    expect(assetFileError(file('logo.png', 'image/svg+xml'))).toMatch(/SVG/);
    expect(assetFileError(file('doc.pdf', 'application/pdf'))).toMatch(/Unsupported/);
    expect(assetFileError(file('big.png', 'image/png', MAX_ASSET_BYTES + 1))).toMatch(/2 MB/);
    expect(assetFileError(file('ok.webp', 'image/webp', MAX_ASSET_BYTES))).toBeNull();
    expect(assetFileError(file('ok.JPG', ''))).toBeNull();
  });

  it('formats sizes', () => {
    expect(formatBytes(null)).toBe('0 B');
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(1536)).toBe('1.5 KB');
    expect(formatBytes(MAX_ASSET_BYTES)).toBe('2.00 MB');
  });
});

describe('useAssetUpload', () => {
  function setup() {
    const onToast = vi.fn();
    return {
      onToast,
      ...renderHook(() => {
        const [assets, setAssets] = useState<DocumentAssetItem[]>([]);
        return { ...useAssetUpload(setAssets, onToast), assets };
      }, undefined),
    };
  }

  it('names the asset after a valid file and refuses an invalid one', () => {
    const { result } = setup();
    act(() => result.current.handleAssetFileSelected(file('bad.svg', 'image/svg+xml')));
    expect(result.current.assetFile).toBeNull();
    expect(result.current.assetError).toMatch(/SVG/);

    act(() => result.current.handleAssetFileSelected(file('customer.logo.png', 'image/png')));
    expect(result.current.assetError).toBeNull();
    expect(result.current.assetName).toBe('customer.logo');
  });

  it('asks for a file before uploading, then uploads and resets the form', async () => {
    const { result, onToast } = setup();
    await act(() => result.current.handleUploadAsset(submit));
    expect(result.current.assetError).toMatch(/Select a valid/);
    expect(adminApi.postFormData).not.toHaveBeenCalled();

    act(() => result.current.handleAssetFileSelected(file('logo.png', 'image/png')));
    act(() => result.current.setAssetKey(' logo-key '));
    vi.mocked(adminApi.postFormData).mockResolvedValue({ id: 'a1', name: 'logo' });
    await act(() => result.current.handleUploadAsset(submit));
    const fd = vi.mocked(adminApi.postFormData).mock.calls[0][1];
    expect(fd.get('assetKey')).toBe('logo-key');
    expect(result.current.assets).toHaveLength(1);
    expect(result.current.assetName).toBe('');
    expect(onToast).toHaveBeenCalledWith('Uploaded raster asset "logo"');
  });
});

describe('useSectionLibrary', () => {
  const sec = (id: string, extra: Partial<DocumentSectionLibraryItem> = {}) =>
    ({ id, sectionKey: `key-${id}`, moduleKey: 'Mod', variant: 'Shared', title: `Title ${id}`, description: '',
      sortOrder: 10, legacyTag: null, visibilityRule: {}, blocks: [], ...extra }) as unknown as DocumentSectionLibraryItem;

  function setup(initial: DocumentSectionLibraryItem[]) {
    const onToast = vi.fn();
    return {
      onToast,
      ...renderHook(() => {
        const [sections, setSections] = useState(initial);
        return { ...useSectionLibrary(sections, setSections, onToast), sections };
      }, undefined),
    };
  }

  it('filters by module, variant and search term', () => {
    const { result } = setup([sec('a', { moduleKey: 'Cover' }), sec('b', { variant: 'Orbit', legacyTag: 'LEG_1' })]);
    expect(result.current.sectionModules).toEqual(['All', 'Cover', 'Mod']);
    act(() => result.current.setSecModuleFilter('Cover'));
    expect(result.current.filteredSections.map((s) => s.id)).toEqual(['a']);
    act(() => result.current.setSecModuleFilter('All'));
    act(() => result.current.setSecSearch('leg_'));
    expect(result.current.filteredSections.map((s) => s.id)).toEqual(['b']);
    act(() => result.current.setSecVariantFilter('Shared'));
    expect(result.current.filteredSections).toEqual([]);
  });

  it('opens a blank form with a default block, or an existing section', () => {
    const { result } = setup([sec('a'), sec('b', { visibilityRule: { whenFlag: 'F' } })]);
    act(() => result.current.openSectionModal(null));
    expect(result.current.showSectionModal).toBe(true);
    expect(result.current.secFormSortOrder).toBe(30);
    expect(JSON.parse(result.current.secFormBlocksJson)[0].type).toBe('HeadingNarrative');
    act(() => result.current.openSectionModal(result.current.sections[1]));
    expect(result.current.secFormKey).toBe('key-b');
    expect(result.current.secFormWhenFlag).toBe('F');
  });

  it('refuses blocks JSON that is not an array', async () => {
    const { result, onToast } = setup([]);
    act(() => result.current.openSectionModal(null));
    act(() => result.current.setSecFormBlocksJson('{"type":"Divider"}'));
    await act(() => result.current.handleSaveLibrarySection(submit));
    expect(onToast).toHaveBeenCalledWith('Blocks JSON must be an array', 'error');
    expect(adminApi.post).not.toHaveBeenCalled();
  });

  it('creates a section and closes the modal', async () => {
    const { result } = setup([]);
    act(() => result.current.openSectionModal(null));
    act(() => result.current.setSecFormTitle(' New '));
    act(() => result.current.setSecFormWhenFlag('Flag'));
    vi.mocked(adminApi.post).mockResolvedValue(sec('n', { title: 'New' }));
    await act(() => result.current.handleSaveLibrarySection(submit));
    expect(adminApi.post).toHaveBeenCalledWith(
      '/api/document-studio/sections',
      expect.objectContaining({ title: 'New', sectionKey: undefined, legacyTag: null, visibilityRule: { whenFlag: 'Flag' } })
    );
    expect(result.current.sections).toHaveLength(1);
    expect(result.current.showSectionModal).toBe(false);
  });
});

describe('useThemeForm', () => {
  const theme = (id: string, extra: Partial<DocumentThemeItem> = {}) =>
    ({ id, slug: id, name: `Theme ${id}`, description: '', primaryColor: '#111111', secondaryColor: '#222222',
      accentColor: '#333333', textColor: '#444444', mutedColor: '#555555', fontFamily: 'Arial',
      headerLogoAssetId: null, coverBackgroundAssetId: null, headerHtml: null, footerHtml: null, customCss: null,
      isDefault: false, ...extra }) as unknown as DocumentThemeItem;

  function setup(initial: DocumentThemeItem[]) {
    const onToast = vi.fn();
    return {
      onToast,
      ...renderHook(() => {
        const [themes, setThemes] = useState(initial);
        return { ...useThemeForm(themes, setThemes, onToast), themes };
      }, undefined),
    };
  }

  it('loads a theme and resets to defaults for a new one', () => {
    const { result } = setup([theme('a')]);
    act(() => result.current.loadThemeIntoForm(theme('a', { headerLogoAssetId: 'logo' })));
    expect(result.current.selectedThemeId).toBe('a');
    expect(result.current.themePrimary).toBe('#111111');
    expect(result.current.themeLogoId).toBe('logo');
    expect(result.current.themeHeaderHtml).toBe('');
    act(() => result.current.handleNewTheme());
    expect(result.current.selectedThemeId).toBe('');
    expect(result.current.themePrimary).toBe('#6b3f6b');
    expect(result.current.themeLogoId).toBe('');
  });

  it('does not save a theme without a name', async () => {
    const { result } = setup([]);
    await act(() => result.current.handleSaveTheme(submit));
    expect(adminApi.post).not.toHaveBeenCalled();
    // The same call with a name does post, so the name was the only thing stopping it
    vi.mocked(adminApi.post).mockResolvedValue(theme('n'));
    vi.mocked(adminApi.get).mockResolvedValue({ themes: [theme('n')] });
    act(() => result.current.setThemeName('New'));
    await act(() => result.current.handleSaveTheme(submit));
    expect(adminApi.post).toHaveBeenCalledWith('/api/document-studio/themes', expect.objectContaining({ name: 'New' }));
  });

  it('archiving the selected theme loads the next one', async () => {
    const { result } = setup([theme('a'), theme('b')]);
    act(() => result.current.loadThemeIntoForm(result.current.themes[0]));
    confirm.mockResolvedValue(true);
    vi.mocked(adminApi.del).mockResolvedValue(undefined);
    await act(() => result.current.handleDeleteTheme(result.current.themes[0]));
    expect(result.current.themes.map((t) => t.id)).toEqual(['b']);
    expect(result.current.selectedThemeId).toBe('b');
  });
});
