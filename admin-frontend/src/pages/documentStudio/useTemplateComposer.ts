import React, { useCallback, useMemo, useState } from 'react';
import { adminApi, ApiError } from '../../api/adminApi';
import { useUnsavedWarning } from '../../hooks/useUnsavedWarning';
import {
  DocumentBlock,
  DocumentBlockType,
  DocumentSectionInstance,
  DocumentSectionLibraryItem,
  DocumentTemplateItem,
  DocumentTemplateSchema,
} from '../../types';
import { createDefaultBlock, defaultPageSettings, DOCUMENT_TYPES, makeId } from './studioModel';
import { confirmDialog } from '../../utils/confirmDialog';

type Toast = (msg: string, kind?: 'info' | 'error') => void;

/** The template being edited in the Templates tab: its draft fields, schema edits and save/publish/clone/archive. */
export function useTemplateComposer(
  templates: DocumentTemplateItem[],
  setTemplates: React.Dispatch<React.SetStateAction<DocumentTemplateItem[]>>,
  onToast: Toast
) {
  const [selectedTemplateId, setSelectedTemplateId] = useState<string>('');
  const [draftName, setDraftName] = useState('');
  const [draftKey, setDraftKey] = useState('');
  const [draftDocType, setDraftDocType] = useState(DOCUMENT_TYPES[0]);
  const [draftTargetApp, setDraftTargetApp] = useState('samsync');
  const [draftDescription, setDraftDescription] = useState('');
  const [draftThemeId, setDraftThemeId] = useState<string>('');
  const [draftIsDefault, setDraftIsDefault] = useState(false);
  const [draftSchema, setDraftSchema] = useState<DocumentTemplateSchema>({
    pageSettings: defaultPageSettings(),
    sections: [],
    customFields: [],
  });
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);
  const [savingTemplate, setSavingTemplate] = useState(false);

  const [selectedSectionIdx, setSelectedSectionIdx] = useState<number>(0);
  const [selectedBlockIdx, setSelectedBlockIdx] = useState<number>(0);
  const [insertLibrarySectionKey, setInsertLibrarySectionKey] = useState<string>('');
  const [showPageSettings, setShowPageSettings] = useState(false);

  const loadTemplateIntoComposer = useCallback((tpl: DocumentTemplateItem) => {
    setSelectedTemplateId(tpl.id);
    setDraftName(tpl.name);
    setDraftKey(tpl.templateKey);
    setDraftDocType(tpl.documentType);
    setDraftTargetApp(tpl.targetApp);
    setDraftDescription(tpl.description);
    setDraftThemeId(tpl.themeId ?? '');
    setDraftIsDefault(tpl.isDefault);
    const schema: DocumentTemplateSchema = tpl.schema
      ? {
          pageSettings: { ...defaultPageSettings(), ...(tpl.schema.pageSettings ?? {}) },
          sections: (tpl.schema.sections ?? []).map((s) => ({
            ...s,
            visibilityRule: s.visibilityRule ?? {},
            blocks: s.blocks ?? [],
          })),
          customFields: tpl.schema.customFields ?? [],
        }
      : { pageSettings: defaultPageSettings(), sections: [], customFields: [] };
    setDraftSchema(schema);
    setSelectedSectionIdx(0);
    setSelectedBlockIdx(0);
    setDirty(false);
  }, []);

  const selectedTemplate = useMemo(
    () => templates.find((t) => t.id === selectedTemplateId) ?? null,
    [templates, selectedTemplateId]
  );

  const currentSection = draftSchema.sections[selectedSectionIdx] ?? null;
  const currentBlock = currentSection?.blocks[selectedBlockIdx] ?? null;

  // Schema mutation helpers
  const mutateSchema = (updater: (prev: DocumentTemplateSchema) => DocumentTemplateSchema) => {
    setDraftSchema((prev) => updater(prev));
    setDirty(true);
  };

  const updateSectionAt = (idx: number, updater: (sec: DocumentSectionInstance) => DocumentSectionInstance) => {
    mutateSchema((prev) => ({
      ...prev,
      sections: prev.sections.map((s, i) => (i === idx ? updater(s) : s)),
    }));
  };

  const updateBlockAt = (secIdx: number, blkIdx: number, updater: (b: DocumentBlock) => DocumentBlock) => {
    updateSectionAt(secIdx, (sec) => ({
      ...sec,
      blocks: sec.blocks.map((b, i) => (i === blkIdx ? updater(b) : b)),
    }));
  };

  const moveSection = (fromIdx: number, toIdx: number) => {
    if (toIdx < 0 || toIdx >= draftSchema.sections.length || fromIdx === toIdx) return;
    mutateSchema((prev) => {
      const next = [...prev.sections];
      const [moved] = next.splice(fromIdx, 1);
      next.splice(toIdx, 0, moved);
      return { ...prev, sections: next };
    });
    setSelectedSectionIdx(toIdx);
  };

  const removeSection = (idx: number) => {
    mutateSchema((prev) => ({
      ...prev,
      sections: prev.sections.filter((_, i) => i !== idx),
    }));
    setSelectedSectionIdx((prev) => Math.max(0, prev - 1));
    setSelectedBlockIdx(0);
  };

  const addBlankSection = () => {
    const newSec: DocumentSectionInstance = {
      id: makeId('sec'),
      sectionKey: makeId('custom-section'),
      moduleKey: 'Custom',
      title: 'New Section',
      visibilityRule: {},
      pageBreakBefore: false,
      includeInToc: true,
      blocks: [createDefaultBlock('HeadingNarrative')],
    };
    mutateSchema((prev) => {
      const next = [...prev.sections, newSec];
      setSelectedSectionIdx(next.length - 1);
      setSelectedBlockIdx(0);
      return { ...prev, sections: next };
    });
  };

  const addSectionFromLibrary = (library: DocumentSectionLibraryItem[]) => {
    const lib = library.find((s) => s.sectionKey === insertLibrarySectionKey);
    if (!lib) return;
    const clonedBlocks = (lib.blocks ?? []).map((b) => ({
      ...b,
      id: makeId('blk'),
    }));
    const newSec: DocumentSectionInstance = {
      id: makeId('sec'),
      sectionKey: lib.sectionKey,
      moduleKey: lib.moduleKey,
      title: lib.title,
      legacyTag: lib.legacyTag,
      visibilityRule: { ...(lib.visibilityRule ?? {}) },
      pageBreakBefore: false,
      includeInToc: true,
      blocks: clonedBlocks,
    };
    mutateSchema((prev) => {
      const next = [...prev.sections, newSec];
      setSelectedSectionIdx(next.length - 1);
      setSelectedBlockIdx(0);
      return { ...prev, sections: next };
    });
    setInsertLibrarySectionKey('');
  };

  const moveBlock = (secIdx: number, fromIdx: number, toIdx: number) => {
    const sec = draftSchema.sections[secIdx];
    if (!sec || toIdx < 0 || toIdx >= sec.blocks.length || fromIdx === toIdx) return;
    updateSectionAt(secIdx, (s) => {
      const next = [...s.blocks];
      const [moved] = next.splice(fromIdx, 1);
      next.splice(toIdx, 0, moved);
      return { ...s, blocks: next };
    });
    setSelectedBlockIdx(toIdx);
  };

  const addBlockToCurrentSection = (type: DocumentBlockType) => {
    if (!currentSection) {
      onToast('Select or add a section first.', 'error');
      return;
    }
    const blk = createDefaultBlock(type);
    const nextIdx = currentSection.blocks.length;
    updateSectionAt(selectedSectionIdx, (s) => ({
      ...s,
      blocks: [...s.blocks, blk],
    }));
    setSelectedBlockIdx(nextIdx);
  };

  const removeBlock = (secIdx: number, blkIdx: number) => {
    updateSectionAt(secIdx, (s) => ({
      ...s,
      blocks: s.blocks.filter((_, i) => i !== blkIdx),
    }));
    setSelectedBlockIdx(0);
  };

  // Template actions
  const handleSaveTemplate = async () => {
    if (!selectedTemplateId) return;
    setSavingTemplate(true);
    try {
      const updated = await adminApi.put<DocumentTemplateItem>(
        `/api/document-studio/templates/${selectedTemplateId}`,
        {
          templateKey: draftKey,
          name: draftName,
          documentType: draftDocType,
          targetApp: draftTargetApp,
          description: draftDescription,
          themeId: draftThemeId || null,
          isDefault: draftIsDefault,
          schema: draftSchema,
        }
      );
      setTemplates((prev) => prev.map((t) => (t.id === updated.id ? updated : t)));
      setDirty(false);
      onToast(`Saved template "${updated.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to save template.', 'error');
    } finally {
      setSavingTemplate(false);
    }
  };

  const handlePublishTemplate = async () => {
    if (!selectedTemplateId) return;
    if (dirty) {
      await handleSaveTemplate();
    }
    try {
      const pub = await adminApi.post<DocumentTemplateItem>(
        `/api/document-studio/templates/${selectedTemplateId}/publish`,
        {}
      );
      setTemplates((prev) => prev.map((t) => (t.id === pub.id ? pub : t)));
      onToast(`Published "${pub.name}" (v${pub.version})`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Publish failed.', 'error');
    }
  };

  const handleCloneTemplate = async () => {
    if (!selectedTemplateId) return;
    try {
      const cloned = await adminApi.post<DocumentTemplateItem>(
        `/api/document-studio/templates/${selectedTemplateId}/clone`,
        {}
      );
      setTemplates((prev) => [...prev, cloned]);
      loadTemplateIntoComposer(cloned);
      onToast(`Cloned as "${cloned.name}" (Draft)`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Clone failed.', 'error');
    }
  };

  const handleDeleteTemplate = async () => {
    if (!selectedTemplate) return;
    if (!(await confirmDialog({ title: `Archive template "${selectedTemplate.name}"?`, confirmLabel: 'Archive' }))) return;
    try {
      await adminApi.del(`/api/document-studio/templates/${selectedTemplate.id}`);
      const remaining = templates.filter((t) => t.id !== selectedTemplate.id);
      setTemplates(remaining);
      if (remaining.length > 0) {
        loadTemplateIntoComposer(remaining[0]);
      } else {
        setSelectedTemplateId('');
      }
      onToast(`Archived "${selectedTemplate.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  return {
    selectedTemplateId,
    selectedTemplate,
    draftName,
    setDraftName,
    draftKey,
    setDraftKey,
    draftDocType,
    setDraftDocType,
    draftTargetApp,
    setDraftTargetApp,
    draftDescription,
    setDraftDescription,
    draftThemeId,
    setDraftThemeId,
    draftIsDefault,
    setDraftIsDefault,
    draftSchema,
    dirty,
    setDirty,
    savingTemplate,
    selectedSectionIdx,
    setSelectedSectionIdx,
    selectedBlockIdx,
    setSelectedBlockIdx,
    insertLibrarySectionKey,
    setInsertLibrarySectionKey,
    showPageSettings,
    setShowPageSettings,
    currentSection,
    currentBlock,
    loadTemplateIntoComposer,
    mutateSchema,
    updateSectionAt,
    updateBlockAt,
    moveSection,
    removeSection,
    addBlankSection,
    addSectionFromLibrary,
    moveBlock,
    addBlockToCurrentSection,
    removeBlock,
    handleSaveTemplate,
    handlePublishTemplate,
    handleCloneTemplate,
    handleDeleteTemplate,
  };
}

export type TemplateComposer = ReturnType<typeof useTemplateComposer>;
