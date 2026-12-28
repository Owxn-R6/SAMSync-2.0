import { act, useState } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../../api/adminApi';
import { DocumentSectionLibraryItem, DocumentTemplateItem } from '../../types';
import { renderHook } from './renderHookForTest';
import { useTemplateComposer } from './useTemplateComposer';

const confirm = vi.hoisted(() => vi.fn<(o: { title: string; message?: string }) => Promise<boolean>>());
vi.mock('../../utils/confirmDialog', () => ({ confirmDialog: confirm }));

vi.mock('../../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() },
}));

const tpl = (id: string, extra: Partial<DocumentTemplateItem> = {}) =>
  ({
    id,
    templateKey: `key-${id}`,
    name: `Template ${id}`,
    documentType: 'Custom',
    targetApp: 'samsync',
    description: '',
    themeId: null,
    version: 1,
    status: 'Draft',
    isDefault: false,
    schema: {
      pageSettings: { size: 'Letter' },
      sections: [
        { id: 's1', sectionKey: 'a', moduleKey: 'A', title: 'A', pageBreakBefore: false, includeInToc: true },
        {
          id: 's2', sectionKey: 'b', moduleKey: 'B', title: 'B', pageBreakBefore: false, includeInToc: true,
          visibilityRule: {}, blocks: [{ id: 'b1', type: 'Divider' }, { id: 'b2', type: 'PageBreak' }],
        },
      ],
    },
    ...extra,
  }) as unknown as DocumentTemplateItem;

function setup(initial: DocumentTemplateItem[] = [tpl('t1'), tpl('t2')]) {
  const onToast = vi.fn();
  const view = renderHook(() => {
    const [templates, setTemplates] = useState(initial);
    return { ...useTemplateComposer(templates, setTemplates, onToast), templates };
  }, undefined);
  act(() => view.result.current.loadTemplateIntoComposer(initial[0]));
  return { ...view, onToast };
}

beforeEach(() => vi.clearAllMocks());

describe('useTemplateComposer', () => {
  it('loads a template and fills in schema defaults', () => {
    const { result } = setup();
    const c = result.current;
    expect(c.selectedTemplateId).toBe('t1');
    expect(c.draftKey).toBe('key-t1');
    expect(c.draftSchema.pageSettings.size).toBe('Letter');
    expect(c.draftSchema.pageSettings.marginTopMm).toBe(16);
    expect(c.draftSchema.sections[0].blocks).toEqual([]);
    expect(c.draftSchema.sections[0].visibilityRule).toEqual({});
    expect(c.draftSchema.customFields).toEqual([]);
    expect(c.dirty).toBe(false);
  });

  it('adds a blank section, selects it and marks the draft dirty', () => {
    const { result } = setup();
    act(() => result.current.addBlankSection());
    const c = result.current;
    expect(c.draftSchema.sections).toHaveLength(3);
    expect(c.selectedSectionIdx).toBe(2);
    expect(c.currentBlock?.type).toBe('HeadingNarrative');
    expect(c.dirty).toBe(true);
  });

  it('moves sections and blocks, ignoring moves past either end', () => {
    const { result } = setup();
    act(() => result.current.moveSection(0, 5));
    expect(result.current.draftSchema.sections.map((s) => s.id)).toEqual(['s1', 's2']);
    expect(result.current.dirty).toBe(false);

    act(() => result.current.moveSection(1, 0));
    expect(result.current.draftSchema.sections.map((s) => s.id)).toEqual(['s2', 's1']);
    expect(result.current.selectedSectionIdx).toBe(0);

    act(() => result.current.moveBlock(0, 0, 1));
    expect(result.current.draftSchema.sections[0].blocks.map((b) => b.id)).toEqual(['b2', 'b1']);
    expect(result.current.selectedBlockIdx).toBe(1);
  });

  it('inserts a library section with fresh block ids and clears the picker', () => {
    const { result } = setup();
    const lib = [{
      id: 'l1', sectionKey: 'lib-a', moduleKey: 'Lib', title: 'Lib A', legacyTag: 'TAG',
      visibilityRule: { whenFlag: 'X' }, blocks: [{ id: 'orig', type: 'Divider' }],
    }] as unknown as DocumentSectionLibraryItem[];
    act(() => result.current.setInsertLibrarySectionKey('lib-a'));
    act(() => result.current.addSectionFromLibrary(lib));
    const added = result.current.draftSchema.sections[2];
    expect(added.sectionKey).toBe('lib-a');
    expect(added.visibilityRule).toEqual({ whenFlag: 'X' });
    expect(added.visibilityRule).not.toBe(lib[0].visibilityRule);
    expect(added.blocks[0].id).not.toBe('orig');
    expect(result.current.insertLibrarySectionKey).toBe('');
  });

  it('needs a selected section before adding a block', () => {
    const { result, onToast } = setup([tpl('t1', { schema: { sections: [] } as never })]);
    act(() => result.current.addBlockToCurrentSection('Divider'));
    expect(onToast).toHaveBeenCalledWith('Select or add a section first.', 'error');
  });

  it('removes a section and moves the selection back one', () => {
    const { result } = setup();
    act(() => result.current.setSelectedSectionIdx(1));
    act(() => result.current.removeSection(1));
    expect(result.current.draftSchema.sections.map((s) => s.id)).toEqual(['s1']);
    expect(result.current.selectedSectionIdx).toBe(0);
  });

  it('saves the draft and clears the dirty flag', async () => {
    const { result, onToast } = setup();
    act(() => result.current.setDraftName('Renamed'));
    act(() => result.current.setDirty(true));
    vi.mocked(adminApi.put).mockResolvedValue(tpl('t1', { name: 'Renamed' }));
    await act(() => result.current.handleSaveTemplate());
    expect(adminApi.put).toHaveBeenCalledWith(
      '/api/document-studio/templates/t1',
      expect.objectContaining({ name: 'Renamed', templateKey: 'key-t1', themeId: null })
    );
    expect(result.current.dirty).toBe(false);
    expect(result.current.templates[0].name).toBe('Renamed');
    expect(onToast).toHaveBeenCalledWith('Saved template "Renamed"');
  });

  it('archiving the selected template loads the next one', async () => {
    const { result } = setup();
    confirm.mockResolvedValue(true);
    vi.mocked(adminApi.del).mockResolvedValue(undefined);
    await act(() => result.current.handleDeleteTemplate());
    expect(result.current.templates.map((t) => t.id)).toEqual(['t2']);
    expect(result.current.selectedTemplateId).toBe('t2');
  });
});
