import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { copyText } from '../utils/copyText';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import {
  ArrowDown,
  ArrowUp,
  CheckCircle2,
  Copy,
  Download,
  Eye,
  FileText,
  GripVertical,
  History,
  Image as ImageIcon,
  Layers,
  Palette,
  Plus,
  RefreshCw,
  Save,
  Search,
  Sparkles,
  Trash2,
  Upload,
} from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { ScaledDocumentPreview } from '../components/ScaledDocumentPreview';
import {
  AccountOption,
  DocumentAssetItem,
  DocumentBlock,
  DocumentBlockType,
  DocumentHistoryResponse,
  DocumentPreviewResponse,
  DocumentSectionInstance,
  DocumentSectionLibraryItem,
  DocumentTemplateItem,
  DocumentTemplateSchema,
  DocumentThemeItem,
  DocumentTocEntry,
  DocumentVariableCatalog,
  PageSettings,
  RepeatingTableColumn,
} from '../types';

interface DocumentStudioPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

type StudioTab = 'templates' | 'sections' | 'themes' | 'history';

const MAX_ASSET_BYTES = 2 * 1024 * 1024; // 2,097,152 bytes

const DOCUMENT_TYPES = [
  'Classic Snow Healthcheck',
  'Classic Snow BuildSheet',
  'Atlas Healthcheck',
  'Atlas Buildsheet',
  'Standard Consultancy',
  'Statement of Work',
  'ORBIT QBR Pack',
  'Custom',
];

const TARGET_APPS = ['samsync', 'orbit', 'shared'];

const SECTION_VARIANTS = ['Shared', 'Healthcheck', 'BuildSheet', 'Consultancy', 'Orbit'];

const BLOCK_PALETTE: { type: DocumentBlockType; label: string; badge?: string }[] = [
  { type: 'CoverPage', label: 'Cover Page' },
  { type: 'AutoToc', label: 'Auto TOC' },
  { type: 'HeadingNarrative', label: 'Heading & Narrative' },
  { type: 'KeyValueTable', label: 'Key-Value Table' },
  { type: 'RepeatingTable', label: 'Repeating Table' },
  { type: 'KpiGrid', label: 'KPI Grid' },
  { type: 'RecommendationsList', label: 'Recommendations' },
  { type: 'SignOffBlock', label: 'Sign-Off Block' },
  { type: 'PageBreak', label: 'Page Break' },
  { type: 'Divider', label: 'Divider' },
  { type: 'CustomHtml', label: 'Custom HTML', badge: 'Sanitized' },
];

function makeId(prefix = 'blk'): string {
  return `${prefix}-${Math.random().toString(36).slice(2, 10)}`;
}

function defaultPageSettings(): PageSettings {
  return {
    size: 'A4',
    orientation: 'portrait',
    marginTopMm: 16,
    marginRightMm: 12,
    marginBottomMm: 18,
    marginLeftMm: 12,
    showHeaderLogo: true,
    showFooter: true,
    showPageNumbers: true,
  };
}

function createDefaultBlock(type: DocumentBlockType): DocumentBlock {
  const id = makeId('blk');
  switch (type) {
    case 'CoverPage':
      return {
        id,
        type,
        title: '{{document_title}}',
        subtitle: '{{Customer_Name}}',
        logoAssetKey: 'softcat-logo',
        backgroundAssetKey: 'softcat-cover-bg',
        metadataPairs: [
          { label: 'Author', valueTemplate: '{{consultant_name}}' },
          { label: 'Date', valueTemplate: '{{document_date}}' },
          { label: 'Status', valueTemplate: '{{document_status}}' },
          { label: 'Sensitivity', valueTemplate: '{{document_sensitivity}}' },
        ],
      };
    case 'AutoToc':
      return { id, type, title: 'Table of Contents' };
    case 'HeadingNarrative':
      return {
        id,
        type,
        title: 'Section Heading',
        subtitle: '{{Customer_Name}}',
        bodyTemplate: 'Enter narrative text or insert {{variables}} below.',
      };
    case 'KeyValueTable':
      return {
        id,
        type,
        title: 'Configuration Summary',
        primaryHeaderLabel: 'Setting',
        valueHeaderLabel: 'Value',
        rows: [{ label: 'Platform Type', valueTemplate: '{{Platform_Type}}' }],
      };
    case 'RepeatingTable':
      return {
        id,
        type,
        title: 'Repeating Table',
        collectionPath: 'Rows_CustomerOverview_Products',
        emptyMessage: 'No records available.',
        columns: [
          { header: 'Component', field: 'ProductName' },
          { header: 'State', field: 'Product_State' },
        ],
      };
    case 'KpiGrid':
      return {
        id,
        type,
        title: 'Key Metrics',
        items: [
          { label: 'Contracted Devices', valueTemplate: '{{Device_Count}}' },
          { label: 'Inventoried Devices', valueTemplate: '{{Inventoried_Devices}}' },
        ],
      };
    case 'RecommendationsList':
      return {
        id,
        type,
        title: 'Recommendations & Advice',
        includeSeverities: ['High', 'Medium', 'Low'],
        emptyMessage: 'No outstanding recommendations.',
      };
    case 'SignOffBlock':
      return {
        id,
        type,
        title: 'Project Sign-Off',
        showSignatureLine: true,
        consultantNameTemplate: '{{Document_ConsultantName}}',
        consultantDateTemplate: '{{Document_ConsultantDate}}',
        consultantSignatureTemplate: '{{Document_ConsultantSignature}}',
        projectedDaysTemplate: '{{Document_DaysProjected}}',
        actualDatesTemplate: '{{Document_DatesActual}}',
        commentsTemplate: '{{Document_ProjectComments}}',
      };
    case 'CustomHtml':
      return {
        id,
        type,
        title: 'Custom HTML Callout',
        htmlContent: '<p><strong>Note for {{Customer_Name}}:</strong> Custom sanitized HTML block.</p>',
      };
    case 'PageBreak':
    case 'Divider':
    default:
      return { id, type };
  }
}

function triggerBlobDownload(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function formatBytes(bytes: number | null | undefined): string {
  if (!bytes || bytes <= 0) return '0 B';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export const DocumentStudioPage: React.FC<DocumentStudioPageProps> = ({ onToast }) => {
  const [activeTab, setActiveTab] = useState<StudioTab>('templates');
  const [loading, setLoading] = useState(true);

  // Core catalog & data
  const [variables, setVariables] = useState<DocumentVariableCatalog | null>(null);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [themes, setThemes] = useState<DocumentThemeItem[]>([]);
  const [assets, setAssets] = useState<DocumentAssetItem[]>([]);
  const [sections, setSections] = useState<DocumentSectionLibraryItem[]>([]);
  const [templates, setTemplates] = useState<DocumentTemplateItem[]>([]);
  const [history, setHistory] = useState<DocumentHistoryResponse>({ snapshots: [], generatedFiles: [] });

  // Tab 1: Composer state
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
  const [dragSectionIdx, setDragSectionIdx] = useState<number | null>(null);
  const [dragBlockIdx, setDragBlockIdx] = useState<number | null>(null);
  const [insertLibrarySectionKey, setInsertLibrarySectionKey] = useState<string>('');
  const [showPageSettings, setShowPageSettings] = useState(false);

  // Variable chip picker
  const [varSearch, setVarSearch] = useState('');
  const [varCategory, setVarCategory] = useState('All');
  const activeFieldRef = useRef<{
    el: HTMLInputElement | HTMLTextAreaElement;
    applyValue: (nextVal: string) => void;
    label: string;
  } | null>(null);
  const [activeFieldLabel, setActiveFieldLabel] = useState<string>('Block body / template');

  // Preview pane
  const [previewAccountId, setPreviewAccountId] = useState<string>('');
  const [previewHtml, setPreviewHtml] = useState<string>('');
  const [previewToc, setPreviewToc] = useState<DocumentTocEntry[]>([]);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [pdfDownloading, setPdfDownloading] = useState(false);

  // New template modal
  const [showNewTemplateModal, setShowNewTemplateModal] = useState(false);
  const [newTplName, setNewTplName] = useState('');
  const [newTplType, setNewTplType] = useState(DOCUMENT_TYPES[0]);
  const [newTplApp, setNewTplApp] = useState('samsync');
  const [newTplDesc, setNewTplDesc] = useState('');

  // Tab 2: Section library state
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

  // Tab 3: Themes & Assets state
  const [selectedThemeId, setSelectedThemeId] = useState<string>('');
  const [themeSlug, setThemeSlug] = useState('');
  const [themeName, setThemeName] = useState('');
  const [themeDesc, setThemeDesc] = useState('');
  const [themePrimary, setThemePrimary] = useState('#6b3f6b');
  const [themeSecondary, setThemeSecondary] = useState('#4a254a');
  const [themeAccent, setThemeAccent] = useState('#8b5a8b');
  const [themeText, setThemeText] = useState('#1f2937');
  const [themeMuted, setThemeMuted] = useState('#555555');
  const [themeFont, setThemeFont] = useState('"Avenir Next LT Pro", "Segoe UI", Arial, sans-serif');
  const [themeLogoId, setThemeLogoId] = useState<string>('');
  const [themeBgId, setThemeBgId] = useState<string>('');
  const [themeHeaderHtml, setThemeHeaderHtml] = useState('');
  const [themeFooterHtml, setThemeFooterHtml] = useState('');
  const [themeCustomCss, setThemeCustomCss] = useState('');
  const [themeIsDefault, setThemeIsDefault] = useState(false);

  const [assetFile, setAssetFile] = useState<File | null>(null);
  const [assetName, setAssetName] = useState('');
  const [assetKey, setAssetKey] = useState('');
  const [assetError, setAssetError] = useState<string | null>(null);
  const [uploadingAsset, setUploadingAsset] = useState(false);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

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

  const loadThemeIntoForm = useCallback((t: DocumentThemeItem) => {
    setSelectedThemeId(t.id);
    setThemeSlug(t.slug);
    setThemeName(t.name);
    setThemeDesc(t.description);
    setThemePrimary(t.primaryColor);
    setThemeSecondary(t.secondaryColor);
    setThemeAccent(t.accentColor);
    setThemeText(t.textColor);
    setThemeMuted(t.mutedColor);
    setThemeFont(t.fontFamily);
    setThemeLogoId(t.headerLogoAssetId ?? '');
    setThemeBgId(t.coverBackgroundAssetId ?? '');
    setThemeHeaderHtml(t.headerHtml ?? '');
    setThemeFooterHtml(t.footerHtml ?? '');
    setThemeCustomCss(t.customCss ?? '');
    setThemeIsDefault(t.isDefault);
  }, []);

  // Read through a ref so picking a theme doesn't reload the whole page
  const themeIdRef = useRef(selectedThemeId);
  useEffect(() => {
    themeIdRef.current = selectedThemeId;
  }, [selectedThemeId]);

  const fetchAll = useCallback(
    (keepTemplateId?: string) =>
      Promise.all([
        adminApi.get<DocumentVariableCatalog>('/api/document-studio/variables'),
        adminApi.get<{ accounts: AccountOption[] }>('/api/document-studio/accounts'),
        adminApi.get<{ themes: DocumentThemeItem[] }>('/api/document-studio/themes'),
        adminApi.get<{ assets: DocumentAssetItem[] }>('/api/document-studio/assets'),
        adminApi.get<{ sections: DocumentSectionLibraryItem[] }>('/api/document-studio/sections'),
        adminApi.get<{ templates: DocumentTemplateItem[] }>('/api/document-studio/templates'),
        adminApi.get<DocumentHistoryResponse>('/api/document-studio/history'),
      ])
        .then(([varsRes, acctsRes, themesRes, assetsRes, secRes, tplRes, histRes]) => {
          setVariables(varsRes);
          setAccounts(acctsRes.accounts ?? []);
          setThemes(themesRes.themes ?? []);
          setAssets(assetsRes.assets ?? []);
          setSections(secRes.sections ?? []);
          setTemplates(tplRes.templates ?? []);
          setHistory(histRes);

          const tpls = tplRes.templates ?? [];
          if (tpls.length > 0) {
            const target =
              (keepTemplateId && tpls.find((t) => t.id === keepTemplateId)) ||
              tpls[0];
            loadTemplateIntoComposer(target);
          }

          const thms = themesRes.themes ?? [];
          if (thms.length > 0 && !themeIdRef.current) {
            loadThemeIntoForm(thms[0]);
          }
        })
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load Document Studio data.', 'error'))
        .finally(() => setLoading(false)),
    [loadTemplateIntoComposer, loadThemeIntoForm, onToast]
  );
  const loadAll = (keepTemplateId?: string) => {
    setLoading(true);
    return fetchAll(keepTemplateId);
  };

  useEffect(() => {
    void fetchAll();
  }, [fetchAll]);

  const refreshHistory = async () => {
    try {
      const histRes = await adminApi.get<DocumentHistoryResponse>('/api/document-studio/history');
      setHistory(histRes);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to refresh history.', 'error');
    }
  };

  // Live Preview fetch (debounced on schema/theme/account change)
  const runPreview = useCallback(async () => {
    if (!selectedTemplateId) return;
    setPreviewLoading(true);
    try {
      const res = await adminApi.post<DocumentPreviewResponse>(
        `/api/document-studio/templates/${selectedTemplateId}/preview`,
        {
          schema: draftSchema,
          themeId: draftThemeId || null,
          accountId: previewAccountId || null,
          sourceApp: draftTargetApp === 'orbit' ? 'orbit' : 'samsync',
        }
      );
      setPreviewHtml(res.combinedPreviewHtml);
      setPreviewToc(res.tocEntries ?? []);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Preview render failed.', 'error');
    } finally {
      setPreviewLoading(false);
    }
  }, [selectedTemplateId, draftSchema, draftThemeId, previewAccountId, draftTargetApp, onToast]);

  useEffect(() => {
    if (!selectedTemplateId || activeTab !== 'templates') return;
    const handle = window.setTimeout(() => {
      void runPreview();
    }, 350);
    return () => window.clearTimeout(handle);
  }, [selectedTemplateId, draftSchema, draftThemeId, previewAccountId, activeTab, runPreview]);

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

  const addSectionFromLibrary = () => {
    const lib = sections.find((s) => s.sectionKey === insertLibrarySectionKey);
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

  // Track active input/textarea for click-to-insert {{variable}} chips
  const registerEditableField =
    (label: string, applyValue: (nextVal: string) => void) =>
    (e: React.FocusEvent<HTMLInputElement | HTMLTextAreaElement>) => {
      activeFieldRef.current = { el: e.currentTarget, applyValue, label };
      setActiveFieldLabel(label);
    };

  const handleInsertVariableChip = (variableKey: string) => {
    const token = `{{${variableKey}}}`;
    const target = activeFieldRef.current;
    if (target && document.body.contains(target.el)) {
      const el = target.el;
      const start = el.selectionStart ?? el.value.length;
      const end = el.selectionEnd ?? el.value.length;
      const nextVal = el.value.slice(0, start) + token + el.value.slice(end);
      target.applyValue(nextVal);
      window.requestAnimationFrame(() => {
        el.focus();
        const cursor = start + token.length;
        el.setSelectionRange(cursor, cursor);
      });
      onToast(`Inserted ${token} into ${target.label}`);
      return;
    }

    // Fallback: append into active block's primary template field if applicable
    if (currentBlock) {
      if (currentBlock.type === 'HeadingNarrative') {
        updateBlockAt(selectedSectionIdx, selectedBlockIdx, (b) => ({
          ...b,
          bodyTemplate: `${b.bodyTemplate ?? ''}${b.bodyTemplate ? ' ' : ''}${token}`,
        }));
        onToast(`Appended ${token} to narrative body`);
        return;
      }
      if (currentBlock.type === 'CustomHtml') {
        updateBlockAt(selectedSectionIdx, selectedBlockIdx, (b) => ({
          ...b,
          htmlContent: `${b.htmlContent ?? ''}${token}`,
        }));
        onToast(`Appended ${token} to Custom HTML`);
        return;
      }
    }

    void copyText(token, onToast, `Copied ${token} to clipboard`);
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
    if (!window.confirm(`Archive template "${selectedTemplate.name}"?`)) return;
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

  const handleCreateTemplate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newTplName.trim()) return;
    try {
      const created = await adminApi.post<DocumentTemplateItem>('/api/document-studio/templates', {
        name: newTplName.trim(),
        documentType: newTplType,
        targetApp: newTplApp,
        description: newTplDesc.trim(),
        themeId: themes.find((t) => t.isDefault)?.id ?? themes[0]?.id ?? null,
        status: 'Draft',
        schema: {
          pageSettings: defaultPageSettings(),
          sections: [
            {
              id: makeId('sec'),
              sectionKey: 'cover-page',
              moduleKey: 'Cover',
              title: 'Cover Page',
              visibilityRule: {},
              pageBreakBefore: false,
              includeInToc: false,
              blocks: [createDefaultBlock('CoverPage')],
            },
            {
              id: makeId('sec'),
              sectionKey: 'auto-toc',
              moduleKey: 'TableOfContents',
              title: 'Table of Contents',
              visibilityRule: {},
              pageBreakBefore: false,
              includeInToc: false,
              blocks: [createDefaultBlock('AutoToc')],
            },
          ],
          customFields: [],
        },
      });
      setTemplates((prev) => [...prev, created]);
      loadTemplateIntoComposer(created);
      setShowNewTemplateModal(false);
      setNewTplName('');
      setNewTplDesc('');
      onToast(`Created draft template "${created.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Create template failed.', 'error');
    }
  };

  const handleDownloadTestPdf = async () => {
    if (!selectedTemplateId) return;
    setPdfDownloading(true);
    try {
      const blob = await adminApi.postBlob(
        `/api/document-studio/templates/${selectedTemplateId}/test-pdf`,
        {
          schema: draftSchema,
          themeId: draftThemeId || null,
          accountId: previewAccountId || null,
          sourceApp: draftTargetApp === 'orbit' ? 'orbit' : 'samsync',
        }
      );
      triggerBlobDownload(blob, `${draftKey || 'template'}-test.pdf`);
      onToast('Downloaded Test PDF');
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Test PDF export failed.', 'error');
    } finally {
      setPdfDownloading(false);
    }
  };

  // Variable chip filtering
  const variableCategories = useMemo(() => {
    const cats = new Set<string>(['All']);
    for (const v of variables?.variables ?? []) {
      cats.add(v.category);
    }
    return Array.from(cats);
  }, [variables]);

  const filteredVariables = useMemo(() => {
    const list = variables?.variables ?? [];
    const term = varSearch.trim().toLowerCase();
    return list
      .filter((v) => varCategory === 'All' || v.category === varCategory)
      .filter(
        (v) =>
          !term ||
          v.key.toLowerCase().includes(term) ||
          v.description.toLowerCase().includes(term) ||
          v.legacyAliases.some((a) => a.toLowerCase().includes(term))
      )
      .slice(0, 80);
  }, [variables, varCategory, varSearch]);

  // Tab 2: Section library filtering & CRUD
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
    if (!window.confirm(`Archive section "${sec.title}"?`)) return;
    try {
      await adminApi.del(`/api/document-studio/sections/${sec.id}`);
      setSections((prev) => prev.filter((s) => s.id !== sec.id));
      onToast(`Archived "${sec.title}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  // Tab 3: Themes & Assets handlers
  const handleNewTheme = () => {
    setSelectedThemeId('');
    setThemeSlug('');
    setThemeName('');
    setThemeDesc('');
    setThemePrimary('#6b3f6b');
    setThemeSecondary('#4a254a');
    setThemeAccent('#8b5a8b');
    setThemeText('#1f2937');
    setThemeMuted('#555555');
    setThemeFont('"Avenir Next LT Pro", "Segoe UI", Arial, sans-serif');
    setThemeLogoId('');
    setThemeBgId('');
    setThemeHeaderHtml('');
    setThemeFooterHtml('');
    setThemeCustomCss('');
    setThemeIsDefault(false);
  };

  const handleSaveTheme = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!themeName.trim()) return;
    const payload = {
      slug: themeSlug.trim() || undefined,
      name: themeName.trim(),
      description: themeDesc.trim(),
      primaryColor: themePrimary,
      secondaryColor: themeSecondary,
      accentColor: themeAccent,
      textColor: themeText,
      mutedColor: themeMuted,
      fontFamily: themeFont.trim(),
      headerLogoAssetId: themeLogoId || null,
      coverBackgroundAssetId: themeBgId || null,
      headerHtml: themeHeaderHtml,
      footerHtml: themeFooterHtml,
      customCss: themeCustomCss,
      isDefault: themeIsDefault,
      isActive: true,
    };

    try {
      if (selectedThemeId) {
        const updated = await adminApi.put<DocumentThemeItem>(
          `/api/document-studio/themes/${selectedThemeId}`,
          payload
        );
        const refreshed = await adminApi.get<{ themes: DocumentThemeItem[] }>('/api/document-studio/themes');
        setThemes(refreshed.themes);
        loadThemeIntoForm(updated);
        onToast(`Saved theme "${updated.name}"`);
      } else {
        const created = await adminApi.post<DocumentThemeItem>('/api/document-studio/themes', payload);
        const refreshed = await adminApi.get<{ themes: DocumentThemeItem[] }>('/api/document-studio/themes');
        setThemes(refreshed.themes);
        loadThemeIntoForm(created);
        onToast(`Created theme "${created.name}"`);
      }
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to save theme.', 'error');
    }
  };

  const handleDeleteTheme = async (t: DocumentThemeItem) => {
    if (!window.confirm(`Archive theme "${t.name}"?`)) return;
    try {
      await adminApi.del(`/api/document-studio/themes/${t.id}`);
      const next = themes.filter((x) => x.id !== t.id);
      setThemes(next);
      if (selectedThemeId === t.id && next.length > 0) {
        loadThemeIntoForm(next[0]);
      }
      onToast(`Archived theme "${t.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete theme failed.', 'error');
    }
  };

  const handleAssetFileSelected = (file: File | null) => {
    setAssetError(null);
    if (!file) {
      setAssetFile(null);
      return;
    }
    const lowerName = file.name.toLowerCase();
    if (
      lowerName.endsWith('.svg') ||
      lowerName.endsWith('.svgz') ||
      file.type.toLowerCase().includes('svg')
    ) {
      setAssetFile(null);
      setAssetError('SVG images are disallowed for XSS safety. Upload PNG, JPEG, or WEBP only.');
      return;
    }
    if (!['image/png', 'image/jpeg', 'image/webp'].includes(file.type.toLowerCase()) &&
        !/\.(png|jpe?g|webp)$/i.test(lowerName)) {
      setAssetFile(null);
      setAssetError('Unsupported format. Only PNG, JPEG, and WEBP raster images are allowed.');
      return;
    }
    if (file.size > MAX_ASSET_BYTES) {
      setAssetFile(null);
      setAssetError(`File exceeds 2 MB limit (${formatBytes(file.size)} > 2.00 MB).`);
      return;
    }
    setAssetFile(file);
    if (!assetName) {
      setAssetName(file.name.replace(/\.[^.]+$/, ''));
    }
  };

  const handleUploadAsset = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!assetFile) {
      setAssetError('Select a valid PNG, JPEG, or WEBP image (max 2 MB).');
      return;
    }

    setUploadingAsset(true);
    setAssetError(null);
    try {
      const fd = new FormData();
      fd.append('file', assetFile);
      if (assetName.trim()) fd.append('name', assetName.trim());
      if (assetKey.trim()) fd.append('assetKey', assetKey.trim());

      const uploaded = await adminApi.postFormData<DocumentAssetItem>('/api/document-studio/assets', fd);
      setAssets((prev) => [...prev, uploaded]);
      setAssetFile(null);
      setAssetName('');
      setAssetKey('');
      if (fileInputRef.current) fileInputRef.current.value = '';
      onToast(`Uploaded raster asset "${uploaded.name}"`);
    } catch (err) {
      const msg = err instanceof ApiError ? err.message : 'Asset upload failed.';
      setAssetError(msg);
      onToast(msg, 'error');
    } finally {
      setUploadingAsset(false);
    }
  };

  const handleDeleteAsset = async (asset: DocumentAssetItem) => {
    if (!window.confirm(`Archive asset "${asset.name}" (${asset.assetKey})?`)) return;
    try {
      await adminApi.del(`/api/document-studio/assets/${asset.id}`);
      setAssets((prev) => prev.filter((a) => a.id !== asset.id));
      onToast(`Archived asset "${asset.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete asset failed.', 'error');
    }
  };

  // Tab 4: Snapshot PDF download
  const handleDownloadSnapshotPdf = async (snapshotId: string, title: string, version: number) => {
    try {
      const blob = await adminApi.getBlob(`/api/document-studio/snapshots/${snapshotId}/pdf`);
      const safeName = title.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'snapshot';
      triggerBlobDownload(blob, `${safeName}-v${version}.pdf`);
      onToast('Downloaded snapshot PDF');
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Snapshot PDF download failed.', 'error');
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Visual Document Studio</h1>
          <p>
            Compose modular A4 healthcheck, buildsheet, consultancy, and ORBIT QBR templates with live preview,
            reusable PowerApps sections, brand themes, and raster assets.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn" onClick={() => void loadAll(selectedTemplateId)}>
            <RefreshCw size={14} />
            <span>Reload Studio</span>
          </button>
        </div>
      </div>

      <div className="tabs" role="tablist">
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'templates'}
          className={`tab-btn ${activeTab === 'templates' ? 'active' : ''}`}
          onClick={() => setActiveTab('templates')}
        >
          <FileText size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
          Templates Visual Composer ({templates.length})
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'sections'}
          className={`tab-btn ${activeTab === 'sections' ? 'active' : ''}`}
          onClick={() => setActiveTab('sections')}
        >
          <Layers size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
          Reusable Section Library ({sections.length})
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'themes'}
          className={`tab-btn ${activeTab === 'themes' ? 'active' : ''}`}
          onClick={() => setActiveTab('themes')}
        >
          <Palette size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
          Brand Themes & Assets ({themes.length} / {assets.length})
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'history'}
          className={`tab-btn ${activeTab === 'history' ? 'active' : ''}`}
          onClick={() => {
            setActiveTab('history');
            void refreshHistory();
          }}
        >
          <History size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
          Generated Artifacts & History ({history.snapshots.length})
        </button>
      </div>

      {loading && <div className="banner banner-info">Loading Document Studio catalog...</div>}

      {/* ================================================================= */}
      {/* TAB 1: TEMPLATES VISUAL BLOCK COMPOSER                            */}
      {/* ================================================================= */}
      {activeTab === 'templates' && (
        <div>
          <div className="card" style={{ marginBottom: 14 }}>
            <div className="doc-studio-toolbar">
              <div className="doc-studio-toolbar-group">
                <select
                  aria-label="Select template"
                  value={selectedTemplateId}
                  style={{ minWidth: 280 }}
                  onChange={(e) => {
                    const tpl = templates.find((t) => t.id === e.target.value);
                    if (tpl) loadTemplateIntoComposer(tpl);
                  }}
                >
                  {templates.map((t) => (
                    <option key={t.id} value={t.id}>
                      [{t.targetApp.toUpperCase()}] {t.name} (v{t.version} · {t.status})
                    </option>
                  ))}
                </select>
                {selectedTemplate && (
                  <span className={`pill ${selectedTemplate.status === 'Published' ? 'pill-green' : 'pill-amber'}`}>
                    {selectedTemplate.status} v{selectedTemplate.version}
                  </span>
                )}
                {dirty && <span className="pill pill-info">Unsaved edits</span>}
              </div>

              <div className="doc-studio-toolbar-group">
                <button type="button" className="btn btn-sm" onClick={() => setShowNewTemplateModal(true)}>
                  <Plus size={13} />
                  <span>New Template</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm"
                  disabled={!selectedTemplateId}
                  onClick={() => void handleCloneTemplate()}
                >
                  <Copy size={13} />
                  <span>Clone</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm"
                  disabled={!selectedTemplateId}
                  onClick={() => setShowPageSettings((s) => !s)}
                >
                  <span>{showPageSettings ? 'Hide Settings' : 'Metadata & Page'}</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm btn-primary"
                  disabled={!selectedTemplateId || savingTemplate}
                  onClick={() => void handleSaveTemplate()}
                >
                  <Save size={13} />
                  <span>{savingTemplate ? 'Saving...' : 'Save Draft'}</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm"
                  disabled={!selectedTemplateId}
                  onClick={() => void handlePublishTemplate()}
                >
                  <CheckCircle2 size={13} />
                  <span>Publish</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm"
                  disabled={!selectedTemplateId || pdfDownloading}
                  onClick={() => void handleDownloadTestPdf()}
                >
                  <Download size={13} />
                  <span>{pdfDownloading ? 'Rendering...' : 'Test PDF'}</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm btn-danger"
                  disabled={!selectedTemplateId}
                  onClick={() => void handleDeleteTemplate()}
                  title="Archive template"
                >
                  <Trash2 size={13} />
                </button>
              </div>
            </div>

            {showPageSettings && selectedTemplate && (
              <div className="modal-section" style={{ marginTop: 8, paddingTop: 12 }}>
                <div className="form-grid">
                  <div className="field">
                    <label>Template Name</label>
                    <input aria-label="Template Name"
                      type="text"
                      value={draftName}
                      onChange={(e) => {
                        setDraftName(e.target.value);
                        setDirty(true);
                      }}
                    />
                  </div>
                  <div className="field">
                    <label>Template Key</label>
                    <input aria-label="Template Key"
                      type="text"
                      className="mono"
                      value={draftKey}
                      onChange={(e) => {
                        setDraftKey(e.target.value);
                        setDirty(true);
                      }}
                    />
                  </div>
                  <div className="field">
                    <label>Document Type</label>
                    <select aria-label="Document Type"
                      value={draftDocType}
                      onChange={(e) => {
                        setDraftDocType(e.target.value);
                        setDirty(true);
                      }}
                    >
                      {DOCUMENT_TYPES.map((dt) => (
                        <option key={dt} value={dt}>
                          {dt}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="field">
                    <label>Target App</label>
                    <select aria-label="Target App"
                      value={draftTargetApp}
                      onChange={(e) => {
                        setDraftTargetApp(e.target.value);
                        setDirty(true);
                      }}
                    >
                      {TARGET_APPS.map((app) => (
                        <option key={app} value={app}>
                          {app}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="field">
                    <label>Brand Theme</label>
                    <select aria-label="Brand Theme"
                      value={draftThemeId}
                      onChange={(e) => {
                        setDraftThemeId(e.target.value);
                        setDirty(true);
                      }}
                    >
                      <option value="">Default Theme</option>
                      {themes.map((th) => (
                        <option key={th.id} value={th.id}>
                          {th.name} ({th.primaryColor})
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="field">
                    <label>Description</label>
                    <input aria-label="Description"
                      type="text"
                      value={draftDescription}
                      onChange={(e) => {
                        setDraftDescription(e.target.value);
                        setDirty(true);
                      }}
                    />
                  </div>
                </div>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 16, marginTop: 10, fontSize: 12.5 }}>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={draftSchema.pageSettings.showHeaderLogo}
                      onChange={(e) =>
                        mutateSchema((p) => ({
                          ...p,
                          pageSettings: { ...p.pageSettings, showHeaderLogo: e.target.checked },
                        }))
                      }
                    />
                    Show Header Logo
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={draftSchema.pageSettings.showFooter}
                      onChange={(e) =>
                        mutateSchema((p) => ({
                          ...p,
                          pageSettings: { ...p.pageSettings, showFooter: e.target.checked },
                        }))
                      }
                    />
                    Show Footer
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={draftSchema.pageSettings.showPageNumbers}
                      onChange={(e) =>
                        mutateSchema((p) => ({
                          ...p,
                          pageSettings: { ...p.pageSettings, showPageNumbers: e.target.checked },
                        }))
                      }
                    />
                    Show Page Numbers
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={draftIsDefault}
                      onChange={(e) => {
                        setDraftIsDefault(e.target.checked);
                        setDirty(true);
                      }}
                    />
                    Default Template for {draftTargetApp}
                  </label>
                </div>
              </div>
            )}
          </div>

          <div className="doc-composer-split">
            {/* LEFT PANE: SECTIONS, BLOCKS, PALETTE & VARIABLE PICKER */}
            <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
              {/* Sections Composer */}
              <div className="card">
                <div className="card-header">
                  <h2 className="card-title">Sections & Blocks ({draftSchema.sections.length})</h2>
                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                    <select
                      aria-label="Insert section from library"
                      value={insertLibrarySectionKey}
                      onChange={(e) => setInsertLibrarySectionKey(e.target.value)}
                      style={{ width: 210 }}
                    >
                      <option value="">Insert from library...</option>
                      {sections.map((s) => (
                        <option key={s.id} value={s.sectionKey}>
                          [{s.moduleKey}] {s.title}
                        </option>
                      ))}
                    </select>
                    <button
                      type="button"
                      className="btn btn-sm"
                      disabled={!insertLibrarySectionKey}
                      onClick={addSectionFromLibrary}
                    >
                      <Plus size={13} />
                      <span>Insert</span>
                    </button>
                    <button type="button" className="btn btn-sm" onClick={addBlankSection}>
                      <Plus size={13} />
                      <span>Blank Section</span>
                    </button>
                  </div>
                </div>

                {draftSchema.sections.length === 0 ? (
                  <div className="banner">No sections yet. Insert from library or add a blank section.</div>
                ) : (
                  draftSchema.sections.map((sec, sIdx) => {
                    const isSelected = sIdx === selectedSectionIdx;
                    return (
                      <div
                        key={sec.id || `${sec.sectionKey}-${sIdx}`}
                        className={`doc-section-card ${isSelected ? 'selected' : ''} ${
                          dragSectionIdx === sIdx ? 'dragging' : ''
                        }`}
                        draggable
                        onDragStart={() => setDragSectionIdx(sIdx)}
                        onDragOver={(e) => e.preventDefault()}
                        onDrop={() => {
                          if (dragSectionIdx !== null) {
                            moveSection(dragSectionIdx, sIdx);
                            setDragSectionIdx(null);
                          }
                        }}
                        onDragEnd={() => setDragSectionIdx(null)}
                      >
                        <div
                          className="doc-section-header"
                          onClick={() => {
                            setSelectedSectionIdx(sIdx);
                            setSelectedBlockIdx(0);
                          }}
                        >
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8, minWidth: 0 }}>
                            <GripVertical size={14} style={{ color: 'var(--muted)', flexShrink: 0 }} />
                            <span className="pill pill-muted">{sIdx + 1}</span>
                            <strong style={{ fontSize: 13, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                              {sec.title || sec.sectionKey}
                            </strong>
                            <span className="pill pill-info">{sec.moduleKey}</span>
                            {sec.visibilityRule?.whenFlag && (
                              <span className="pill pill-amber">if {sec.visibilityRule.whenFlag}</span>
                            )}
                          </div>
                          <div style={{ display: 'flex', gap: 4, flexShrink: 0 }} onClick={(e) => e.stopPropagation()}>
                            <button
                              type="button"
                              className="btn btn-sm"
                              disabled={sIdx === 0}
                              onClick={() => moveSection(sIdx, sIdx - 1)}
                              title="Move section up"
                            >
                              <ArrowUp size={12} />
                            </button>
                            <button
                              type="button"
                              className="btn btn-sm"
                              disabled={sIdx === draftSchema.sections.length - 1}
                              onClick={() => moveSection(sIdx, sIdx + 1)}
                              title="Move section down"
                            >
                              <ArrowDown size={12} />
                            </button>
                            <button
                              type="button"
                              className="btn btn-sm btn-danger"
                              onClick={() => removeSection(sIdx)}
                              title="Remove section"
                            >
                              <Trash2 size={12} />
                            </button>
                          </div>
                        </div>

                        {isSelected && (
                          <div className="doc-section-body">
                            <div className="form-grid">
                              <div className="field">
                                <label>Section Title</label>
                                <input aria-label="Section Title"
                                  type="text"
                                  value={sec.title}
                                  onFocus={registerEditableField('Section Title', (val) =>
                                    updateSectionAt(sIdx, (s) => ({ ...s, title: val }))
                                  )}
                                  onChange={(e) => updateSectionAt(sIdx, (s) => ({ ...s, title: e.target.value }))}
                                />
                              </div>
                              <div className="field">
                                <label>Module Key</label>
                                <input aria-label="Module Key"
                                  type="text"
                                  value={sec.moduleKey}
                                  onChange={(e) => updateSectionAt(sIdx, (s) => ({ ...s, moduleKey: e.target.value }))}
                                />
                              </div>
                            </div>

                            {/* Visibility Rule Editor */}
                            <div
                              style={{
                                padding: 10,
                                borderRadius: 8,
                                border: '1px solid var(--border)',
                                background: 'var(--surface)',
                              }}
                            >
                              <div style={{ fontSize: 12, fontWeight: 600, marginBottom: 8 }}>
                                Visibility Rule & Layout
                              </div>
                              <div className="form-grid">
                                <div className="field">
                                  <label>When Flag</label>
                                  <select aria-label="When Flag"
                                    value={sec.visibilityRule?.whenFlag ?? ''}
                                    onChange={(e) =>
                                      updateSectionAt(sIdx, (s) => ({
                                        ...s,
                                        visibilityRule: { ...s.visibilityRule, whenFlag: e.target.value || null },
                                      }))
                                    }
                                  >
                                    <option value="">Always visible (no flag)</option>
                                    {(variables?.flags ?? []).map((f) => (
                                      <option key={f.key} value={f.key}>
                                        {f.key} ({f.moduleName})
                                      </option>
                                    ))}
                                  </select>
                                </div>
                                <div className="field">
                                  <label>Collection Min-Rows Guard</label>
                                  <select aria-label="Collection Min-Rows Guard"
                                    value={sec.visibilityRule?.collectionPath ?? ''}
                                    onChange={(e) =>
                                      updateSectionAt(sIdx, (s) => ({
                                        ...s,
                                        visibilityRule: {
                                          ...s.visibilityRule,
                                          collectionPath: e.target.value || null,
                                        },
                                      }))
                                    }
                                  >
                                    <option value="">None</option>
                                    {(variables?.collections ?? []).map((c) => (
                                      <option key={c.key} value={c.key}>
                                        {c.key}
                                      </option>
                                    ))}
                                  </select>
                                </div>
                                <div className="field">
                                  <label>Min Rows</label>
                                  <input aria-label="Min Rows"
                                    type="number"
                                    min={0}
                                    value={sec.visibilityRule?.minRows ?? 0}
                                    onChange={(e) =>
                                      updateSectionAt(sIdx, (s) => ({
                                        ...s,
                                        visibilityRule: {
                                          ...s.visibilityRule,
                                          minRows: Math.max(0, Number(e.target.value) || 0),
                                        },
                                      }))
                                    }
                                  />
                                </div>
                              </div>
                              <div style={{ display: 'flex', gap: 16, marginTop: 8, fontSize: 12 }}>
                                <label style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                                  <input
                                    type="checkbox"
                                    checked={Boolean(sec.visibilityRule?.negateFlag)}
                                    onChange={(e) =>
                                      updateSectionAt(sIdx, (s) => ({
                                        ...s,
                                        visibilityRule: { ...s.visibilityRule, negateFlag: e.target.checked },
                                      }))
                                    }
                                  />
                                  Negate Flag
                                </label>
                                <label style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                                  <input
                                    type="checkbox"
                                    checked={sec.pageBreakBefore}
                                    onChange={(e) =>
                                      updateSectionAt(sIdx, (s) => ({ ...s, pageBreakBefore: e.target.checked }))
                                    }
                                  />
                                  Page Break Before
                                </label>
                                <label style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                                  <input
                                    type="checkbox"
                                    checked={sec.includeInToc}
                                    onChange={(e) =>
                                      updateSectionAt(sIdx, (s) => ({ ...s, includeInToc: e.target.checked }))
                                    }
                                  />
                                  Include in Auto-TOC
                                </label>
                              </div>
                            </div>

                            {/* 9+1 Block Palette */}
                            <div>
                              <div style={{ fontSize: 12, fontWeight: 600, marginBottom: 6 }}>
                                Add Block to Section (9+1 Palette)
                              </div>
                              <div className="doc-palette">
                                {BLOCK_PALETTE.map((item) => (
                                  <button
                                    key={item.type}
                                    type="button"
                                    className="doc-palette-btn"
                                    onClick={() => addBlockToCurrentSection(item.type)}
                                  >
                                    <Plus size={11} />
                                    <span>{item.label}</span>
                                    {item.badge && <span className="pill pill-info">{item.badge}</span>}
                                  </button>
                                ))}
                              </div>
                            </div>

                            {/* Blocks List & Editor */}
                            <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                              {sec.blocks.map((blk, bIdx) => {
                                const blkSelected = bIdx === selectedBlockIdx;
                                return (
                                  <div
                                    key={blk.id || `${blk.type}-${bIdx}`}
                                    className={`doc-block-card ${blkSelected ? 'selected' : ''}`}
                                    draggable
                                    onDragStart={(e) => {
                                      e.stopPropagation();
                                      setDragBlockIdx(bIdx);
                                    }}
                                    onDragOver={(e) => {
                                      e.preventDefault();
                                      e.stopPropagation();
                                    }}
                                    onDrop={(e) => {
                                      e.stopPropagation();
                                      if (dragBlockIdx !== null) {
                                        moveBlock(sIdx, dragBlockIdx, bIdx);
                                        setDragBlockIdx(null);
                                      }
                                    }}
                                    onDragEnd={() => setDragBlockIdx(null)}
                                    onClick={() => setSelectedBlockIdx(bIdx)}
                                  >
                                    <div className="doc-block-header">
                                      <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                                        <GripVertical size={13} style={{ color: 'var(--muted)' }} />
                                        <span className="pill pill-info">{blk.type}</span>
                                        <strong style={{ fontSize: 12.5 }}>
                                          {blk.title || blk.collectionPath || '(untitled block)'}
                                        </strong>
                                      </div>
                                      <div style={{ display: 'flex', gap: 4 }}>
                                        <button
                                          type="button"
                                          className="btn btn-sm"
                                          disabled={bIdx === 0}
                                          onClick={(e) => {
                                            e.stopPropagation();
                                            moveBlock(sIdx, bIdx, bIdx - 1);
                                          }}
                                        >
                                          <ArrowUp size={11} />
                                        </button>
                                        <button
                                          type="button"
                                          className="btn btn-sm"
                                          disabled={bIdx === sec.blocks.length - 1}
                                          onClick={(e) => {
                                            e.stopPropagation();
                                            moveBlock(sIdx, bIdx, bIdx + 1);
                                          }}
                                        >
                                          <ArrowDown size={11} />
                                        </button>
                                        <button
                                          type="button"
                                          className="btn btn-sm btn-danger"
                                          onClick={(e) => {
                                            e.stopPropagation();
                                            removeBlock(sIdx, bIdx);
                                          }}
                                        >
                                          <Trash2 size={11} />
                                        </button>
                                      </div>
                                    </div>

                                    {blkSelected && (
                                      <BlockPropertyEditor
                                        block={blk}
                                        variables={variables}
                                        assets={assets}
                                        onChange={(next) => updateBlockAt(sIdx, bIdx, () => next)}
                                        registerEditableField={registerEditableField}
                                      />
                                    )}
                                  </div>
                                );
                              })}
                            </div>
                          </div>
                        )}
                      </div>
                    );
                  })
                )}
              </div>

              {/* Click-to-Insert Variable Chips Drawer */}
              <div className="card">
                <div className="card-header">
                  <div>
                    <h2 className="card-title">
                      <Sparkles size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                      Variable Chips ({variables?.allLegacyFieldTags.length ?? 0} Legacy Tags + Dot-Paths)
                    </h2>
                    <div style={{ fontSize: 11.5, color: 'var(--muted)', marginTop: 2 }}>
                      Target field: <span className="mono">{activeFieldLabel}</span> — click any chip to insert{' '}
                      <code>{'{{variable}}'}</code>
                    </div>
                  </div>
                </div>
                <div style={{ display: 'flex', gap: 8, marginBottom: 8, flexWrap: 'wrap' }}>
                  <div style={{ flex: 1, minWidth: 180 }}>
                    <input aria-label="Filter variables (e.g. Customer_Name, SLM_, orbit.)"
                      type="text"
                      placeholder="Filter variables (e.g. Customer_Name, SLM_, orbit.)"
                      value={varSearch}
                      onChange={(e) => setVarSearch(e.target.value)}
                    />
                  </div>
                  <select aria-label="Variable category"
                    value={varCategory}
                    onChange={(e) => setVarCategory(e.target.value)}
                    style={{ width: 170 }}
                  >
                    {variableCategories.map((cat) => (
                      <option key={cat} value={cat}>
                        {cat}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="doc-var-chips">
                  {filteredVariables.map((v) => (
                    <button
                      key={v.key}
                      type="button"
                      className="doc-var-chip"
                      title={`${v.description}${v.legacyAliases.length ? ` | Legacy: ${v.legacyAliases.join(', ')}` : ''}`}
                      onClick={() => handleInsertVariableChip(v.key)}
                    >
                      {`{{${v.key}}}`}
                    </button>
                  ))}
                  {filteredVariables.length === 0 && (
                    <span style={{ fontSize: 12, color: 'var(--muted)' }}>No matching variables.</span>
                  )}
                </div>
              </div>
            </div>

            {/* RIGHT PANE: LIVE SPLIT-SCREEN A4 PREVIEW */}
            <div className="card doc-preview-pane">
              <div className="card-header" style={{ marginBottom: 6 }}>
                <h2 className="card-title">
                  <Eye size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                  Live A4 Split-Screen Preview
                </h2>
                <div style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
                  <select
                    aria-label="Preview customer data"
                    value={previewAccountId}
                    onChange={(e) => setPreviewAccountId(e.target.value)}
                    style={{ width: 190 }}
                  >
                    <option value="">Sample Telemetry Data</option>
                    {accounts.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.name}
                      </option>
                    ))}
                  </select>
                  <button type="button" className="btn btn-sm" onClick={() => void runPreview()} disabled={previewLoading}>
                    <RefreshCw size={12} />
                    <span>{previewLoading ? 'Rendering...' : 'Refresh'}</span>
                  </button>
                </div>
              </div>

              {previewToc.length > 0 && (
                <div style={{ fontSize: 11.5, color: 'var(--text-secondary)', display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                  <span style={{ fontWeight: 600 }}>Auto-TOC ({previewToc.length}):</span>
                  {previewToc.map((t) => (
                    <span key={t.id} className="pill pill-muted">
                      {t.index}. {t.title}
                    </span>
                  ))}
                </div>
              )}

              <ScaledDocumentPreview
                html={previewHtml || '<html><body><p style="font-family:sans-serif;padding:24px;color:#666;">Select a template to preview A4 output.</p></body></html>'}
                pageSize={draftSchema.pageSettings?.size}
                orientation={draftSchema.pageSettings?.orientation}
                title="Live A4 Document Preview"
              />
            </div>
          </div>
        </div>
      )}

      {/* ================================================================= */}
      {/* TAB 2: REUSABLE SECTION LIBRARY                                   */}
      {/* ================================================================= */}
      {activeTab === 'sections' && (
        <div className="card">
          <div className="card-header">
            <div>
              <h2 className="card-title">Reusable Section Library ({filteredSections.length} / {sections.length})</h2>
              <p style={{ margin: '4px 0 0', fontSize: 12.5, color: 'var(--text-secondary)' }}>
                Seeded from PowerAppsDocumentDesign (36 legacy sub-sections across 12 modules) plus ORBIT QBR sections.
              </p>
            </div>
            <button type="button" className="btn btn-primary btn-sm" onClick={() => openSectionModal(null)}>
              <Plus size={13} />
              <span>New Section</span>
            </button>
          </div>

          <div style={{ display: 'flex', gap: 10, marginBottom: 14, flexWrap: 'wrap' }}>
            <div style={{ flex: 1, minWidth: 220, position: 'relative' }}>
              <Search size={14} style={{ position: 'absolute', left: 10, top: 10, color: 'var(--muted)' }} />
              <input aria-label="Search sections by title, key, module, or legacy tag..."
                type="text"
                style={{ paddingLeft: 32 }}
                placeholder="Search sections by title, key, module, or legacy tag..."
                value={secSearch}
                onChange={(e) => setSecSearch(e.target.value)}
              />
            </div>
            <select aria-label="Filter sections by module"
              value={secModuleFilter}
              onChange={(e) => setSecModuleFilter(e.target.value)}
              style={{ width: 200 }}
            >
              {sectionModules.map((m) => (
                <option key={m} value={m}>
                  Module: {m}
                </option>
              ))}
            </select>
            <select aria-label="Filter sections by variant"
              value={secVariantFilter}
              onChange={(e) => setSecVariantFilter(e.target.value)}
              style={{ width: 170 }}
            >
              <option value="All">Variant: All</option>
              {SECTION_VARIANTS.map((v) => (
                <option key={v} value={v}>
                  Variant: {v}
                </option>
              ))}
            </select>
          </div>

          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Title</th>
                  <th>Section Key</th>
                  <th>Module</th>
                  <th>Variant</th>
                  <th>Legacy Tag</th>
                  <th>Blocks</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {filteredSections.map((sec) => (
                  <tr key={sec.id}>
                    <td>
                      <strong>{sec.title}</strong>
                      {sec.isSystem && (
                        <span className="pill pill-muted" style={{ marginLeft: 6 }}>
                          System
                        </span>
                      )}
                      {sec.description && (
                        <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{sec.description}</div>
                      )}
                    </td>
                    <td className="mono">{sec.sectionKey}</td>
                    <td>
                      <span className="pill pill-info">{sec.moduleKey}</span>
                    </td>
                    <td>
                      <span className="pill pill-muted">{sec.variant}</span>
                    </td>
                    <td className="mono" style={{ fontSize: 11.5 }}>
                      {sec.legacyTag || '—'}
                    </td>
                    <td>{sec.blocks?.length ?? 0}</td>
                    <td>
                      <div style={{ display: 'flex', gap: 6 }}>
                        <button type="button" className="btn btn-sm" onClick={() => openSectionModal(sec)}>
                          Edit
                        </button>
                        <button
                          type="button"
                          className="btn btn-sm btn-danger"
                          onClick={() => void handleDeleteLibrarySection(sec)}
                        >
                          <Trash2 size={12} />
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* ================================================================= */}
      {/* TAB 3: BRAND THEMES & RASTER ASSETS                               */}
      {/* ================================================================= */}
      {activeTab === 'themes' && (
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(420px, 1fr))', gap: 16 }}>
          {/* Brand Themes Editor */}
          <div className="card">
            <div className="card-header">
              <h2 className="card-title">
                <Palette size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                Brand Themes ({themes.length})
              </h2>
              <button type="button" className="btn btn-sm" onClick={handleNewTheme}>
                <Plus size={13} />
                <span>New Theme</span>
              </button>
            </div>

            <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginBottom: 14 }}>
              {themes.map((t) => (
                <button
                  key={t.id}
                  type="button"
                  className={`btn btn-sm ${selectedThemeId === t.id ? 'btn-primary' : ''}`}
                  onClick={() => loadThemeIntoForm(t)}
                >
                  <span
                    style={{
                      width: 10,
                      height: 10,
                      borderRadius: '50%',
                      background: t.primaryColor,
                      border: '1px solid rgba(255,255,255,0.4)',
                    }}
                  />
                  <span>{t.name}</span>
                  {t.isDefault && <span className="pill pill-green">Default</span>}
                </button>
              ))}
            </div>

            <form onSubmit={(e) => void handleSaveTheme(e)} style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
              <div className="form-grid">
                <div className="field">
                  <label>Theme Name</label>
                  <input aria-label="Theme Name" type="text" required value={themeName} onChange={(e) => setThemeName(e.target.value)} />
                </div>
                <div className="field">
                  <label>Slug</label>
                  <input aria-label="Slug" type="text" className="mono" value={themeSlug} onChange={(e) => setThemeSlug(e.target.value)} />
                </div>
              </div>
              <div className="field">
                <label>Description</label>
                <input aria-label="Description" type="text" value={themeDesc} onChange={(e) => setThemeDesc(e.target.value)} />
              </div>

              <div className="form-grid">
                <div className="field">
                  <label>Primary Color</label>
                  <div className="doc-color-swatch">
                    <input aria-label="Primary Color" type="color" value={themePrimary} onChange={(e) => setThemePrimary(e.target.value)} />
                    <input aria-label="Primary Color (value)" type="text" className="mono" value={themePrimary} onChange={(e) => setThemePrimary(e.target.value)} />
                  </div>
                </div>
                <div className="field">
                  <label>Secondary Color</label>
                  <div className="doc-color-swatch">
                    <input aria-label="Secondary Color" type="color" value={themeSecondary} onChange={(e) => setThemeSecondary(e.target.value)} />
                    <input aria-label="Secondary Color (value)" type="text" className="mono" value={themeSecondary} onChange={(e) => setThemeSecondary(e.target.value)} />
                  </div>
                </div>
                <div className="field">
                  <label>Accent Color</label>
                  <div className="doc-color-swatch">
                    <input aria-label="Accent Color" type="color" value={themeAccent} onChange={(e) => setThemeAccent(e.target.value)} />
                    <input aria-label="Accent Color (value)" type="text" className="mono" value={themeAccent} onChange={(e) => setThemeAccent(e.target.value)} />
                  </div>
                </div>
                <div className="field">
                  <label>Body Text Color</label>
                  <div className="doc-color-swatch">
                    <input aria-label="Body Text Color" type="color" value={themeText} onChange={(e) => setThemeText(e.target.value)} />
                    <input aria-label="Body Text Color (value)" type="text" className="mono" value={themeText} onChange={(e) => setThemeText(e.target.value)} />
                  </div>
                </div>
                <div className="field">
                  <label>Muted Color</label>
                  <div className="doc-color-swatch">
                    <input aria-label="Muted Color" type="color" value={themeMuted} onChange={(e) => setThemeMuted(e.target.value)} />
                    <input aria-label="Muted Color (value)" type="text" className="mono" value={themeMuted} onChange={(e) => setThemeMuted(e.target.value)} />
                  </div>
                </div>
                <div className="field">
                  <label>Font Family</label>
                  <input aria-label="Font Family" type="text" value={themeFont} onChange={(e) => setThemeFont(e.target.value)} />
                </div>
              </div>

              <div className="form-grid">
                <div className="field">
                  <label>Header Logo Asset</label>
                  <select aria-label="Header Logo Asset" value={themeLogoId} onChange={(e) => setThemeLogoId(e.target.value)}>
                    <option value="">Default (softcat-logo)</option>
                    {assets.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.name} ({a.assetKey})
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Cover Background Asset</label>
                  <select aria-label="Cover Background Asset" value={themeBgId} onChange={(e) => setThemeBgId(e.target.value)}>
                    <option value="">Default (softcat-cover-bg)</option>
                    {assets.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.name} ({a.assetKey})
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <div className="field">
                <label>Custom Header HTML (optional override, sanitized)</label>
                <textarea aria-label="Custom Header HTML (optional override, sanitized)" rows={2} className="mono" value={themeHeaderHtml} onChange={(e) => setThemeHeaderHtml(e.target.value)} />
              </div>
              <div className="field">
                <label>Custom Footer HTML (optional override, sanitized)</label>
                <textarea aria-label="Custom Footer HTML (optional override, sanitized)" rows={2} className="mono" value={themeFooterHtml} onChange={(e) => setThemeFooterHtml(e.target.value)} />
              </div>
              <div className="field">
                <label>Custom Print CSS (sanitized)</label>
                <textarea aria-label="Custom Print CSS (sanitized)" rows={3} className="mono" value={themeCustomCss} onChange={(e) => setThemeCustomCss(e.target.value)} />
              </div>

              <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
                <input
                  type="checkbox"
                  checked={themeIsDefault}
                  onChange={(e) => setThemeIsDefault(e.target.checked)}
                />
                Set as Default Brand Theme
              </label>

              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
                {selectedThemeId && !themeIsDefault ? (
                  <button
                    type="button"
                    className="btn btn-danger"
                    onClick={() => {
                      const t = themes.find((x) => x.id === selectedThemeId);
                      if (t) void handleDeleteTheme(t);
                    }}
                  >
                    <Trash2 size={13} />
                    <span>Archive Theme</span>
                  </button>
                ) : (
                  <span />
                )}
                <button type="submit" className="btn btn-primary">
                  <Save size={13} />
                  <span>{selectedThemeId ? 'Update Theme' : 'Create Theme'}</span>
                </button>
              </div>
            </form>
          </div>

          {/* Raster Assets Uploader & Library */}
          <div className="card">
            <div className="card-header">
              <h2 className="card-title">
                <ImageIcon size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                Raster Brand Assets ({assets.length})
              </h2>
              <span className="pill pill-info">PNG / JPEG / WEBP · Max 2 MB · No SVG</span>
            </div>

            <form
              onSubmit={(e) => void handleUploadAsset(e)}
              style={{
                padding: 12,
                borderRadius: 10,
                border: '1px dashed var(--border-strong)',
                background: 'var(--surface-alt)',
                marginBottom: 14,
                display: 'flex',
                flexDirection: 'column',
                gap: 10,
              }}
            >
              <div className="form-grid">
                <div className="field">
                  <label>Select Raster Image (.png, .jpg, .jpeg, .webp)</label>
                  <input aria-label="Select Raster Image (.png, .jpg, .jpeg, .webp)"
                    ref={fileInputRef}
                    type="file"
                    accept=".png,.jpg,.jpeg,.webp,image/png,image/jpeg,image/webp"
                    onChange={(e) => handleAssetFileSelected(e.target.files?.[0] ?? null)}
                  />
                </div>
                <div className="field">
                  <label>Display Name</label>
                  <input aria-label="Display Name"
                    type="text"
                    value={assetName}
                    onChange={(e) => setAssetName(e.target.value)}
                    placeholder="Customer Logo"
                  />
                </div>
                <div className="field">
                  <label>Asset Key (optional)</label>
                  <input aria-label="Asset Key (optional)"
                    type="text"
                    className="mono"
                    value={assetKey}
                    onChange={(e) => setAssetKey(e.target.value)}
                    placeholder="customer-logo"
                  />
                </div>
              </div>

              {assetError && (
                <div className="banner banner-error" style={{ marginBottom: 0 }}>
                  {assetError}
                </div>
              )}

              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <span style={{ fontSize: 12, color: 'var(--muted)' }}>
                  {assetFile ? `${assetFile.name} (${formatBytes(assetFile.size)})` : 'No file selected'}
                </span>
                <button type="submit" className="btn btn-primary btn-sm" disabled={uploadingAsset}>
                  <Upload size={13} />
                  <span>{uploadingAsset ? 'Uploading...' : 'Upload Raster Asset'}</span>
                </button>
              </div>
            </form>

            <div className="doc-asset-grid">
              {assets.map((asset) => (
                <div key={asset.id} className="doc-asset-card">
                  <div className="doc-asset-thumb">
                    <img src={asset.rawUrl} alt={asset.name} />
                  </div>
                  <div style={{ padding: 10, display: 'flex', flexDirection: 'column', gap: 4 }}>
                    <strong style={{ fontSize: 13 }}>{asset.name}</strong>
                    <div className="mono" style={{ fontSize: 11, color: 'var(--info-fg)' }}>
                      {asset.assetKey}
                    </div>
                    <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                      {asset.contentType} · {formatBytes(asset.sizeBytes)}
                      {asset.widthPx && asset.heightPx ? ` · ${asset.widthPx}×${asset.heightPx}` : ''}
                    </div>
                    <div className="mono" style={{ fontSize: 10.5, color: 'var(--muted)' }}>
                      SHA256: {asset.sha256.slice(0, 14)}…
                    </div>
                    <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 4 }}>
                      <button
                        type="button"
                        className="btn btn-sm btn-danger"
                        onClick={() => void handleDeleteAsset(asset)}
                      >
                        <Trash2 size={12} />
                        <span>Archive</span>
                      </button>
                    </div>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      )}

      {/* ================================================================= */}
      {/* TAB 4: GENERATED ARTIFACTS & SNAPSHOT HISTORY                     */}
      {/* ================================================================= */}
      {activeTab === 'history' && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <div className="card">
            <div className="card-header">
              <h2 className="card-title">Immutable Document Snapshots ({history.snapshots.length})</h2>
              <button type="button" className="btn btn-sm" onClick={() => void refreshHistory()}>
                <RefreshCw size={12} />
                <span>Refresh</span>
              </button>
            </div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Title</th>
                    <th>Source</th>
                    <th>Account</th>
                    <th>Template</th>
                    <th>Version</th>
                    <th>Status</th>
                    <th>Size</th>
                    <th>Created</th>
                    <th>PDF</th>
                  </tr>
                </thead>
                <tbody>
                  {history.snapshots.map((s) => (
                    <tr key={s.id}>
                      <td>
                        <strong>{s.title}</strong>
                      </td>
                      <td>
                        <span className="pill pill-info">{s.sourceApp}</span>
                      </td>
                      <td>{s.accountName || '—'}</td>
                      <td>{s.templateName ? `${s.templateName} (v${s.templateVersion})` : '—'}</td>
                      <td className="mono">v{s.versionNumber}</td>
                      <td>
                        <span className={`pill ${s.status === 'Final' ? 'pill-green' : 'pill-amber'}`}>
                          {s.status}
                          {s.isFrozen ? ' · Frozen' : ''}
                        </span>
                      </td>
                      <td className="mono">{formatBytes(s.pdfSizeBytes)}</td>
                      <td style={{ fontSize: 12, color: 'var(--muted)' }}>
                        {new Date(s.createdAt).toLocaleString()}
                      </td>
                      <td>
                        <button
                          type="button"
                          className="btn btn-sm"
                          onClick={() => void handleDownloadSnapshotPdf(s.id, s.title, s.versionNumber)}
                        >
                          <Download size={12} />
                          <span>PDF</span>
                        </button>
                      </td>
                    </tr>
                  ))}
                  {history.snapshots.length === 0 && (
                    <tr>
                      <td colSpan={9} style={{ textAlign: 'center', color: 'var(--muted)' }}>
                        No document snapshots recorded yet.
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h2 className="card-title">Generated Files Queue & Blobs ({history.generatedFiles.length})</h2>
            </div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Source App</th>
                    <th>Artifact Type</th>
                    <th>Account</th>
                    <th>Status</th>
                    <th>Blob URI</th>
                    <th>Requested</th>
                  </tr>
                </thead>
                <tbody>
                  {history.generatedFiles.map((g) => (
                    <tr key={g.id}>
                      <td>
                        <span className="pill pill-info">{g.sourceApp}</span>
                      </td>
                      <td className="mono">{g.artifactType}</td>
                      <td>{g.accountName || '—'}</td>
                      <td>
                        <span
                          className={`pill ${
                            g.status === 'Completed' || g.status === 'Succeeded' ? 'pill-green' : 'pill-amber'
                          }`}
                        >
                          {g.status} ({g.progressPct}%)
                        </span>
                      </td>
                      <td className="mono" style={{ fontSize: 11.5 }}>
                        {g.blobUri || '—'}
                      </td>
                      <td style={{ fontSize: 12, color: 'var(--muted)' }}>
                        {new Date(g.requestedAt).toLocaleString()}
                      </td>
                    </tr>
                  ))}
                  {history.generatedFiles.length === 0 && (
                    <tr>
                      <td colSpan={6} style={{ textAlign: 'center', color: 'var(--muted)' }}>
                        No generated files recorded yet.
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* ================================================================= */}
      {/* MODAL: NEW TEMPLATE                                               */}
      {/* ================================================================= */}
      {showNewTemplateModal && (
        <div className="modal-backdrop" data-dismiss onClick={() => setShowNewTemplateModal(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h2>Create Document Template</h2>
            </div>
            <form onSubmit={(e) => void handleCreateTemplate(e)} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
              <div className="field">
                <label>Template Name</label>
                <input aria-label="Template Name"
                  type="text"
                  required
                  value={newTplName}
                  onChange={(e) => setNewTplName(e.target.value)}
                  placeholder="Custom Snow Executive Pack"
                />
              </div>
              <div className="form-grid">
                <div className="field">
                  <label>Document Type</label>
                  <select aria-label="Document Type" value={newTplType} onChange={(e) => setNewTplType(e.target.value)}>
                    {DOCUMENT_TYPES.map((dt) => (
                      <option key={dt} value={dt}>
                        {dt}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Target App</label>
                  <select aria-label="Target App" value={newTplApp} onChange={(e) => setNewTplApp(e.target.value)}>
                    {TARGET_APPS.map((a) => (
                      <option key={a} value={a}>
                        {a}
                      </option>
                    ))}
                  </select>
                </div>
              </div>
              <div className="field">
                <label>Description</label>
                <input aria-label="Description"
                  type="text"
                  value={newTplDesc}
                  onChange={(e) => setNewTplDesc(e.target.value)}
                  placeholder="Purpose and audience for this template"
                />
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setShowNewTemplateModal(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  <Plus size={13} />
                  <span>Create Template</span>
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* ================================================================= */}
      {/* MODAL: CREATE / EDIT LIBRARY SECTION                              */}
      {/* ================================================================= */}
      {showSectionModal && (
        <div className="modal-backdrop" data-dismiss onClick={() => setShowSectionModal(false)}>
          <div className="modal modal-wide" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h2>{editingSection ? `Edit Section: ${editingSection.title}` : 'Create Reusable Section'}</h2>
            </div>
            <form onSubmit={(e) => void handleSaveLibrarySection(e)} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
              <div className="form-grid">
                <div className="field">
                  <label>Section Title</label>
                  <input aria-label="Section Title" type="text" required value={secFormTitle} onChange={(e) => setSecFormTitle(e.target.value)} />
                </div>
                <div className="field">
                  <label>Section Key</label>
                  <input aria-label="Section Key" type="text" className="mono" value={secFormKey} onChange={(e) => setSecFormKey(e.target.value)} />
                </div>
                <div className="field">
                  <label>Module Key</label>
                  <input aria-label="Module Key" type="text" required value={secFormModule} onChange={(e) => setSecFormModule(e.target.value)} />
                </div>
                <div className="field">
                  <label>Variant</label>
                  <select aria-label="Variant" value={secFormVariant} onChange={(e) => setSecFormVariant(e.target.value)}>
                    {SECTION_VARIANTS.map((v) => (
                      <option key={v} value={v}>
                        {v}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Legacy PowerApps Tag (optional)</label>
                  <input aria-label="Legacy PowerApps Tag (optional)" type="text" className="mono" value={secFormLegacyTag} onChange={(e) => setSecFormLegacyTag(e.target.value)} />
                </div>
                <div className="field">
                  <label>Sort Order</label>
                  <input aria-label="Sort Order"
                    type="number"
                    value={secFormSortOrder}
                    onChange={(e) => setSecFormSortOrder(Number(e.target.value) || 0)}
                  />
                </div>
              </div>

              <div className="form-grid">
                <div className="field">
                  <label>Visibility Flag</label>
                  <select aria-label="Visibility Flag" value={secFormWhenFlag} onChange={(e) => setSecFormWhenFlag(e.target.value)}>
                    <option value="">Always visible</option>
                    {(variables?.flags ?? []).map((f) => (
                      <option key={f.key} value={f.key}>
                        {f.key}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Description</label>
                  <input aria-label="Description" type="text" value={secFormDesc} onChange={(e) => setSecFormDesc(e.target.value)} />
                </div>
              </div>

              <div className="field">
                <label>Blocks JSON</label>
                <textarea aria-label="Blocks JSON"
                  rows={10}
                  className="mono"
                  value={secFormBlocksJson}
                  onChange={(e) => setSecFormBlocksJson(e.target.value)}
                />
              </div>

              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setShowSectionModal(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  <Save size={13} />
                  <span>{editingSection ? 'Update Section' : 'Create Section'}</span>
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};

// =============================================================================
// Sub-component: Context-Sensitive Block Property Editor + Repeating Table RAG
// =============================================================================

interface BlockPropertyEditorProps {
  block: DocumentBlock;
  variables: DocumentVariableCatalog | null;
  assets: DocumentAssetItem[];
  onChange: (next: DocumentBlock) => void;
  registerEditableField: (
    label: string,
    applyValue: (nextVal: string) => void
  ) => (e: React.FocusEvent<HTMLInputElement | HTMLTextAreaElement>) => void;
}

const BlockPropertyEditor: React.FC<BlockPropertyEditorProps> = ({
  block,
  variables,
  assets,
  onChange,
  registerEditableField,
}) => {
  const collections = variables?.collections ?? [];
  const selectedCollection = collections.find(
    (c) =>
      c.key.toLowerCase() === (block.collectionPath ?? '').toLowerCase() ||
      c.legacyAliases.some((a) => a.toLowerCase() === (block.collectionPath ?? '').toLowerCase())
  );

  if (block.type === 'PageBreak' || block.type === 'Divider') {
    return (
      <div style={{ fontSize: 12, color: 'var(--muted)' }}>
        {block.type === 'PageBreak'
          ? 'Forces a clean A4 page break before the next block.'
          : 'Renders a horizontal visual divider rule.'}
      </div>
    );
  }

  if (block.type === 'AutoToc') {
    return (
      <div className="field">
        <label>TOC Heading</label>
        <input aria-label="TOC Heading"
          type="text"
          value={block.title ?? ''}
          onChange={(e) => onChange({ ...block, title: e.target.value })}
        />
      </div>
    );
  }

  if (block.type === 'CoverPage') {
    const pairs = block.metadataPairs ?? [];
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div className="form-grid">
          <div className="field">
            <label>Cover Title</label>
            <input aria-label="Cover Title"
              type="text"
              value={block.title ?? ''}
              onFocus={registerEditableField('Cover Title', (val) => onChange({ ...block, title: val }))}
              onChange={(e) => onChange({ ...block, title: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Customer / Subtitle</label>
            <input aria-label="Customer / Subtitle"
              type="text"
              value={block.subtitle ?? ''}
              onFocus={registerEditableField('Cover Subtitle', (val) => onChange({ ...block, subtitle: val }))}
              onChange={(e) => onChange({ ...block, subtitle: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Logo Asset Key</label>
            <select aria-label="Logo Asset Key"
              value={block.logoAssetKey ?? ''}
              onChange={(e) => onChange({ ...block, logoAssetKey: e.target.value })}
            >
              <option value="softcat-logo">softcat-logo (Default)</option>
              {assets.map((a) => (
                <option key={a.id} value={a.assetKey}>
                  {a.name} ({a.assetKey})
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label>Background Asset Key</label>
            <select aria-label="Background Asset Key"
              value={block.backgroundAssetKey ?? ''}
              onChange={(e) => onChange({ ...block, backgroundAssetKey: e.target.value })}
            >
              <option value="softcat-cover-bg">softcat-cover-bg (Default)</option>
              {assets.map((a) => (
                <option key={a.id} value={a.assetKey}>
                  {a.name} ({a.assetKey})
                </option>
              ))}
            </select>
          </div>
        </div>
        <div style={{ fontSize: 12, fontWeight: 600 }}>Cover Metadata Pairs</div>
        {pairs.map((p, idx) => (
          <div key={idx} style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
            <input aria-label="Label"
              type="text"
              placeholder="Label"
              value={p.label}
              onChange={(e) =>
                onChange({
                  ...block,
                  metadataPairs: pairs.map((x, i) => (i === idx ? { ...x, label: e.target.value } : x)),
                })
              }
            />
            <input aria-label="Value template"
              type="text"
              placeholder="{{token}}"
              value={p.valueTemplate}
              onFocus={registerEditableField(`Cover Meta (${p.label})`, (val) =>
                onChange({
                  ...block,
                  metadataPairs: pairs.map((x, i) => (i === idx ? { ...x, valueTemplate: val } : x)),
                })
              )}
              onChange={(e) =>
                onChange({
                  ...block,
                  metadataPairs: pairs.map((x, i) => (i === idx ? { ...x, valueTemplate: e.target.value } : x)),
                })
              }
            />
            <button
              type="button"
              className="btn btn-sm btn-danger"
              onClick={() =>
                onChange({ ...block, metadataPairs: pairs.filter((_, i) => i !== idx) })
              }
            >
              <Trash2 size={11} />
            </button>
          </div>
        ))}
        <div>
          <button
            type="button"
            className="btn btn-sm"
            onClick={() =>
              onChange({
                ...block,
                metadataPairs: [...pairs, { label: 'Field', valueTemplate: '{{document_status}}' }],
              })
            }
          >
            <Plus size={11} />
            <span>Add Metadata Pair</span>
          </button>
        </div>
      </div>
    );
  }

  if (block.type === 'HeadingNarrative') {
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div className="form-grid">
          <div className="field">
            <label>Heading</label>
            <input aria-label="Heading"
              type="text"
              value={block.title ?? ''}
              onFocus={registerEditableField('Heading', (val) => onChange({ ...block, title: val }))}
              onChange={(e) => onChange({ ...block, title: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Subtitle</label>
            <input aria-label="Subtitle"
              type="text"
              value={block.subtitle ?? ''}
              onFocus={registerEditableField('Subtitle', (val) => onChange({ ...block, subtitle: val }))}
              onChange={(e) => onChange({ ...block, subtitle: e.target.value })}
            />
          </div>
        </div>
        <div className="field">
          <label>Narrative Body Template</label>
          <textarea aria-label="Narrative Body Template"
            rows={4}
            value={block.bodyTemplate ?? ''}
            onFocus={registerEditableField('Narrative Body', (val) => onChange({ ...block, bodyTemplate: val }))}
            onChange={(e) => onChange({ ...block, bodyTemplate: e.target.value })}
          />
        </div>
      </div>
    );
  }

  if (block.type === 'KeyValueTable') {
    const rows = block.rows ?? [];
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div className="form-grid">
          <div className="field">
            <label>Table Title</label>
            <input aria-label="Table Title"
              type="text"
              value={block.title ?? ''}
              onChange={(e) => onChange({ ...block, title: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Primary Column Header</label>
            <input aria-label="Primary Column Header"
              type="text"
              value={block.primaryHeaderLabel ?? ''}
              onChange={(e) => onChange({ ...block, primaryHeaderLabel: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Value Column Header</label>
            <input aria-label="Value Column Header"
              type="text"
              value={block.valueHeaderLabel ?? ''}
              onChange={(e) => onChange({ ...block, valueHeaderLabel: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Suggested Value Header (optional)</label>
            <input aria-label="Suggested Value Header (optional)"
              type="text"
              value={block.suggestedHeaderLabel ?? ''}
              onChange={(e) => onChange({ ...block, suggestedHeaderLabel: e.target.value })}
            />
          </div>
        </div>
        <div style={{ fontSize: 12, fontWeight: 600 }}>Rows ({rows.length})</div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6, maxHeight: 240, overflowY: 'auto' }}>
          {rows.map((r, idx) => (
            <div key={idx} style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr auto', gap: 6 }}>
              <input aria-label="Setting Label"
                type="text"
                placeholder="Setting Label"
                value={r.label}
                onChange={(e) =>
                  onChange({
                    ...block,
                    rows: rows.map((x, i) => (i === idx ? { ...x, label: e.target.value } : x)),
                  })
                }
              />
              <input aria-label="Value template"
                type="text"
                placeholder="{{value}}"
                value={r.valueTemplate}
                onFocus={registerEditableField(`Row ${idx + 1} Value`, (val) =>
                  onChange({
                    ...block,
                    rows: rows.map((x, i) => (i === idx ? { ...x, valueTemplate: val } : x)),
                  })
                )}
                onChange={(e) =>
                  onChange({
                    ...block,
                    rows: rows.map((x, i) => (i === idx ? { ...x, valueTemplate: e.target.value } : x)),
                  })
                }
              />
              <input aria-label="Suggested (optional)"
                type="text"
                placeholder="Suggested (optional)"
                value={r.suggestedValueTemplate ?? ''}
                onChange={(e) =>
                  onChange({
                    ...block,
                    rows: rows.map((x, i) =>
                      i === idx ? { ...x, suggestedValueTemplate: e.target.value || null } : x
                    ),
                  })
                }
              />
              <button
                type="button"
                className="btn btn-sm btn-danger"
                onClick={() => onChange({ ...block, rows: rows.filter((_, i) => i !== idx) })}
              >
                <Trash2 size={11} />
              </button>
            </div>
          ))}
        </div>
        <div>
          <button
            type="button"
            className="btn btn-sm"
            onClick={() =>
              onChange({
                ...block,
                rows: [...rows, { label: 'New Setting', valueTemplate: '{{Customer_Name}}' }],
              })
            }
          >
            <Plus size={11} />
            <span>Add Row</span>
          </button>
        </div>
      </div>
    );
  }

  if (block.type === 'RepeatingTable') {
    const columns = block.columns ?? [];
    const updateCol = (idx: number, updater: (c: RepeatingTableColumn) => RepeatingTableColumn) => {
      onChange({ ...block, columns: columns.map((c, i) => (i === idx ? updater(c) : c)) });
    };

    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
        <div className="form-grid">
          <div className="field">
            <label>Table Title</label>
            <input aria-label="Table Title"
              type="text"
              value={block.title ?? ''}
              onFocus={registerEditableField('Repeating Table Title', (val) => onChange({ ...block, title: val }))}
              onChange={(e) => onChange({ ...block, title: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Data Collection Path</label>
            <select aria-label="Data Collection Path"
              value={block.collectionPath ?? ''}
              onChange={(e) => onChange({ ...block, collectionPath: e.target.value })}
            >
              <option value="">Select collection...</option>
              {collections.map((c) => (
                <option key={c.key} value={c.key}>
                  {c.key} {c.legacyAliases.length ? `(${c.legacyAliases[0]})` : ''}
                </option>
              ))}
              {block.collectionPath &&
                !collections.some(
                  (c) =>
                    c.key === block.collectionPath ||
                    c.legacyAliases.includes(block.collectionPath ?? '')
                ) && (
                  <option value={block.collectionPath}>{block.collectionPath} (custom)</option>
                )}
            </select>
          </div>
          <div className="field">
            <label>Empty Message</label>
            <input aria-label="Empty Message"
              type="text"
              value={block.emptyMessage ?? ''}
              onChange={(e) => onChange({ ...block, emptyMessage: e.target.value })}
            />
          </div>
        </div>

        {selectedCollection && (
          <div style={{ fontSize: 11.5, color: 'var(--text-secondary)' }}>
            Available row fields:{' '}
            {selectedCollection.fields.map((f) => (
              <code key={f} style={{ marginRight: 6 }}>
                {f}
              </code>
            ))}
          </div>
        )}

        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
          <div style={{ fontSize: 12, fontWeight: 600 }}>
            Repeating Table Columns & RAG Badges (
            <span className="rag-dot rag-dot-red" title="Red #cc0000" />{' '}
            <span className="rag-dot rag-dot-amber" title="Amber #ffbf00" />{' '}
            <span className="rag-dot rag-dot-green" title="Green #00cc00" />)
          </div>
          <button
            type="button"
            className="btn btn-sm"
            onClick={() =>
              onChange({
                ...block,
                columns: [
                  ...columns,
                  { header: 'Column', field: selectedCollection?.fields[0] ?? 'field' },
                ],
              })
            }
          >
            <Plus size={11} />
            <span>Add Column</span>
          </button>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
          {columns.map((col, idx) => {
            const isRag = Boolean(col.ragField);
            return (
              <div
                key={idx}
                style={{
                  display: 'grid',
                  gridTemplateColumns: '1.1fr 1.1fr 0.6fr auto auto',
                  gap: 6,
                  alignItems: 'center',
                }}
              >
                <input aria-label="Column Header"
                  type="text"
                  placeholder="Column Header"
                  value={col.header}
                  onChange={(e) => updateCol(idx, (c) => ({ ...c, header: e.target.value }))}
                />
                <input aria-label="Field name"
                  type="text"
                  className="mono"
                  placeholder="Field name"
                  value={col.field}
                  onChange={(e) =>
                    updateCol(idx, (c) => ({
                      ...c,
                      field: e.target.value,
                      ragField: c.ragField ? e.target.value : null,
                    }))
                  }
                />
                <input aria-label="Width (e.g. 90px)"
                  type="text"
                  placeholder="Width (e.g. 90px)"
                  value={col.width ?? ''}
                  onChange={(e) => updateCol(idx, (c) => ({ ...c, width: e.target.value || null }))}
                />
                <label
                  style={{ display: 'flex', alignItems: 'center', gap: 4, fontSize: 11.5, whiteSpace: 'nowrap' }}
                  title="Render field value as Red (#cc0000) / Amber (#ffbf00) / Green (#00cc00) RAG badge"
                >
                  <input
                    type="checkbox"
                    checked={isRag}
                    onChange={(e) =>
                      updateCol(idx, (c) => ({
                        ...c,
                        ragField: e.target.checked ? c.field || 'rag' : null,
                      }))
                    }
                  />
                  <span>RAG</span>
                  {isRag && <span className="rag-dot rag-dot-green" />}
                </label>
                <button
                  type="button"
                  className="btn btn-sm btn-danger"
                  onClick={() => onChange({ ...block, columns: columns.filter((_, i) => i !== idx) })}
                >
                  <Trash2 size={11} />
                </button>
              </div>
            );
          })}
        </div>

        <div className="form-grid" style={{ marginTop: 4 }}>
          <div className="field">
            <label>Nested Sub-Collection Path (optional, e.g. Rows_ServerPurposeVersions)</label>
            <input aria-label="Nested Sub-Collection Path (optional, e.g. Rows_ServerPurposeVersions)"
              type="text"
              className="mono"
              value={block.nestedCollectionPath ?? ''}
              onChange={(e) => onChange({ ...block, nestedCollectionPath: e.target.value || null })}
            />
          </div>
          <div className="field">
            <label>Nested Title Template</label>
            <input aria-label="Nested Title Template"
              type="text"
              value={block.nestedTitleTemplate ?? ''}
              onChange={(e) => onChange({ ...block, nestedTitleTemplate: e.target.value || null })}
            />
          </div>
        </div>
      </div>
    );
  }

  if (block.type === 'KpiGrid') {
    const items = block.items ?? [];
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div className="field">
          <label>KPI Grid Title (optional)</label>
          <input aria-label="KPI Grid Title (optional)"
            type="text"
            value={block.title ?? ''}
            onChange={(e) => onChange({ ...block, title: e.target.value })}
          />
        </div>
        {items.map((it, idx) => (
          <div key={idx} style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr auto', gap: 6 }}>
            <input aria-label="Label"
              type="text"
              placeholder="Label"
              value={it.label}
              onChange={(e) =>
                onChange({
                  ...block,
                  items: items.map((x, i) => (i === idx ? { ...x, label: e.target.value } : x)),
                })
              }
            />
            <input aria-label="Value template"
              type="text"
              placeholder="{{value}}"
              value={it.valueTemplate}
              onFocus={registerEditableField(`KPI ${idx + 1} Value`, (val) =>
                onChange({
                  ...block,
                  items: items.map((x, i) => (i === idx ? { ...x, valueTemplate: val } : x)),
                })
              )}
              onChange={(e) =>
                onChange({
                  ...block,
                  items: items.map((x, i) => (i === idx ? { ...x, valueTemplate: e.target.value } : x)),
                })
              }
            />
            <input aria-label="RAG field (optional)"
              type="text"
              placeholder="RAG field (optional)"
              value={it.ragField ?? ''}
              onChange={(e) =>
                onChange({
                  ...block,
                  items: items.map((x, i) => (i === idx ? { ...x, ragField: e.target.value || null } : x)),
                })
              }
            />
            <button
              type="button"
              className="btn btn-sm btn-danger"
              onClick={() => onChange({ ...block, items: items.filter((_, i) => i !== idx) })}
            >
              <Trash2 size={11} />
            </button>
          </div>
        ))}
        <div>
          <button
            type="button"
            className="btn btn-sm"
            onClick={() =>
              onChange({
                ...block,
                items: [...items, { label: 'KPI Metric', valueTemplate: '{{Device_Count}}' }],
              })
            }
          >
            <Plus size={11} />
            <span>Add KPI Card</span>
          </button>
        </div>
      </div>
    );
  }

  if (block.type === 'RecommendationsList') {
    const sevs = block.includeSeverities ?? ['High', 'Medium', 'Low'];
    const toggleSev = (sev: string) => {
      const next = sevs.includes(sev) ? sevs.filter((s) => s !== sev) : [...sevs, sev];
      onChange({ ...block, includeSeverities: next });
    };
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div className="form-grid">
          <div className="field">
            <label>Heading</label>
            <input aria-label="Heading"
              type="text"
              value={block.title ?? ''}
              onChange={(e) => onChange({ ...block, title: e.target.value })}
            />
          </div>
          <div className="field">
            <label>Empty Message</label>
            <input aria-label="Empty Message"
              type="text"
              value={block.emptyMessage ?? ''}
              onChange={(e) => onChange({ ...block, emptyMessage: e.target.value })}
            />
          </div>
        </div>
        <div style={{ display: 'flex', gap: 14, fontSize: 12.5 }}>
          {(['High', 'Medium', 'Low'] as const).map((sev) => (
            <label key={sev} style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
              <input type="checkbox" checked={sevs.includes(sev)} onChange={() => toggleSev(sev)} />
              <span>{sev}</span>
            </label>
          ))}
        </div>
      </div>
    );
  }

  if (block.type === 'SignOffBlock') {
    return (
      <div className="form-grid">
        <div className="field">
          <label>Sign-Off Title</label>
          <input aria-label="Sign-Off Title"
            type="text"
            value={block.title ?? ''}
            onChange={(e) => onChange({ ...block, title: e.target.value })}
          />
        </div>
        <div className="field">
          <label>Consultant Name Template</label>
          <input aria-label="Consultant Name Template"
            type="text"
            value={block.consultantNameTemplate ?? '{{Document_ConsultantName}}'}
            onChange={(e) => onChange({ ...block, consultantNameTemplate: e.target.value })}
          />
        </div>
        <div className="field">
          <label>Projected Days Template</label>
          <input aria-label="Projected Days Template"
            type="text"
            value={block.projectedDaysTemplate ?? '{{Document_DaysProjected}}'}
            onChange={(e) => onChange({ ...block, projectedDaysTemplate: e.target.value })}
          />
        </div>
        <div className="field">
          <label>Actual Dates Template</label>
          <input aria-label="Actual Dates Template"
            type="text"
            value={block.actualDatesTemplate ?? '{{Document_DatesActual}}'}
            onChange={(e) => onChange({ ...block, actualDatesTemplate: e.target.value })}
          />
        </div>
        <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
          <input
            type="checkbox"
            checked={block.showSignatureLine ?? true}
            onChange={(e) => onChange({ ...block, showSignatureLine: e.target.checked })}
          />
          Include Customer Signature Line
        </label>
      </div>
    );
  }

  // CustomHtml
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div className="field">
        <label>Custom HTML (escape hatch — sanitized server-side; script/svg/on* stripped)</label>
        <textarea aria-label="Custom HTML (escape hatch — sanitized server-side; script/svg/on* stripped)"
          rows={5}
          className="mono"
          value={block.htmlContent ?? ''}
          onFocus={registerEditableField('Custom HTML', (val) => onChange({ ...block, htmlContent: val }))}
          onChange={(e) => onChange({ ...block, htmlContent: e.target.value })}
        />
      </div>
    </div>
  );
};
