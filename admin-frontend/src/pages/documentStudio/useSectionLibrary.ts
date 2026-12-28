import React, { useMemo, useState } from 'react';
import { adminApi, ApiError } from '../../api/adminApi';
import { DocumentBlock, DocumentSectionLibraryItem } from '../../types';
import { createDefaultBlock } from './studioModel';
import { confirmDialog } from '../../utils/confirmDialog';

type Toast = (msg: string, kind?: 'info' | 'error') => void;

/** Section library tab: filters, the create/edit modal form, and save/archive. */
export function useSectionLibrary(
  sections: DocumentSectionLibraryItem[],
  setSections: React.Dispatch<React.SetStateAction<DocumentSectionLibraryItem[]>>,
  onToast: Toast
) {
  const [secSearch, setSecSearch] = useState('');
  const [secModuleFilter, setSecModuleFilter] = useState('All');
  const [secVariantFilter, setSecVariantFilter] = useState('All');
  const [editingSection, setEditingSection] = useState<DocumentSectionLibraryItem | null>(null);
  const [showSectionModal, setShowSectionModal] = useState(false);
  const [secFormKey, setSecFormKey] = useState('');
  const [secFormModule, setSecFormModule] = useState('Custom');
  const [secFormVariant, setSecFormVariant] = useState('Shared');
  const [secFormTitle, setSecFormTitle] = useState('');
  const [secFormDesc, setSecFormDesc] = useState('');
  const [secFormLegacyTag, setSecFormLegacyTag] = useState('');
  const [secFormSortOrder, setSecFormSortOrder] = useState(100);
  const [secFormWhenFlag, setSecFormWhenFlag] = useState('');
  const [secFormBlocksJson, setSecFormBlocksJson] = useState('[]');

  const sectionModules = useMemo(() => {
    const mods = new Set<string>(['All']);
    for (const s of sections) mods.add(s.moduleKey);
    return Array.from(mods);
  }, [sections]);

  const filteredSections = useMemo(() => {
    const term = secSearch.trim().toLowerCase();
    return sections.filter((s) => {
      if (secModuleFilter !== 'All' && s.moduleKey !== secModuleFilter) return false;
      if (secVariantFilter !== 'All' && s.variant !== secVariantFilter) return false;
      if (!term) return true;
      return (
        s.title.toLowerCase().includes(term) ||
        s.sectionKey.toLowerCase().includes(term) ||
        s.moduleKey.toLowerCase().includes(term) ||
        (s.legacyTag?.toLowerCase().includes(term) ?? false)
      );
    });
  }, [sections, secSearch, secModuleFilter, secVariantFilter]);

  const openSectionModal = (sec: DocumentSectionLibraryItem | null) => {
    setEditingSection(sec);
    if (sec) {
      setSecFormKey(sec.sectionKey);
      setSecFormModule(sec.moduleKey);
      setSecFormVariant(sec.variant);
      setSecFormTitle(sec.title);
      setSecFormDesc(sec.description);
      setSecFormLegacyTag(sec.legacyTag ?? '');
      setSecFormSortOrder(sec.sortOrder);
      setSecFormWhenFlag(sec.visibilityRule?.whenFlag ?? '');
      setSecFormBlocksJson(JSON.stringify(sec.blocks ?? [], null, 2));
    } else {
      setSecFormKey('');
      setSecFormModule('Custom');
      setSecFormVariant('Shared');
      setSecFormTitle('');
      setSecFormDesc('');
      setSecFormLegacyTag('');
      setSecFormSortOrder((sections.length + 1) * 10);
      setSecFormWhenFlag('');
      setSecFormBlocksJson(JSON.stringify([createDefaultBlock('HeadingNarrative')], null, 2));
    }
    setShowSectionModal(true);
  };

  const handleSaveLibrarySection = async (e: React.FormEvent) => {
    e.preventDefault();
    let parsedBlocks: DocumentBlock[];
    try {
      parsedBlocks = JSON.parse(secFormBlocksJson) as DocumentBlock[];
      if (!Array.isArray(parsedBlocks)) throw new Error('Blocks JSON must be an array');
    } catch (err) {
      onToast(err instanceof Error ? err.message : 'Invalid Blocks JSON', 'error');
      return;
    }

    const payload = {
      sectionKey: secFormKey.trim() || undefined,
      moduleKey: secFormModule.trim(),
      variant: secFormVariant,
      title: secFormTitle.trim(),
      description: secFormDesc.trim(),
      sortOrder: secFormSortOrder,
      legacyTag: secFormLegacyTag.trim() || null,
      visibilityRule: secFormWhenFlag ? { whenFlag: secFormWhenFlag } : {},
      blocks: parsedBlocks,
    };

    try {
      if (editingSection) {
        const updated = await adminApi.put<DocumentSectionLibraryItem>(
          `/api/document-studio/sections/${editingSection.id}`,
          payload
        );
        setSections((prev) => prev.map((s) => (s.id === updated.id ? updated : s)));
        onToast(`Updated section "${updated.title}"`);
      } else {
        const created = await adminApi.post<DocumentSectionLibraryItem>(
          '/api/document-studio/sections',
          payload
        );
        setSections((prev) => [...prev, created]);
        onToast(`Created section "${created.title}"`);
      }
      setShowSectionModal(false);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to save section.', 'error');
    }
  };

  const handleDeleteLibrarySection = async (sec: DocumentSectionLibraryItem) => {
    if (!(await confirmDialog({ title: `Archive section "${sec.title}"?`, confirmLabel: 'Archive' }))) return;
    try {
      await adminApi.del(`/api/document-studio/sections/${sec.id}`);
      setSections((prev) => prev.filter((s) => s.id !== sec.id));
      onToast(`Archived "${sec.title}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  return {
    secSearch,
    setSecSearch,
    secModuleFilter,
    setSecModuleFilter,
    secVariantFilter,
    setSecVariantFilter,
    sectionModules,
    filteredSections,
    editingSection,
    showSectionModal,
    setShowSectionModal,
    secFormKey,
    setSecFormKey,
    secFormModule,
    setSecFormModule,
    secFormVariant,
    setSecFormVariant,
    secFormTitle,
    setSecFormTitle,
    secFormDesc,
    setSecFormDesc,
    secFormLegacyTag,
    setSecFormLegacyTag,
    secFormSortOrder,
    setSecFormSortOrder,
    secFormWhenFlag,
    setSecFormWhenFlag,
    secFormBlocksJson,
    setSecFormBlocksJson,
    openSectionModal,
    handleSaveLibrarySection,
    handleDeleteLibrarySection,
  };
}

export type SectionLibrary = ReturnType<typeof useSectionLibrary>;
