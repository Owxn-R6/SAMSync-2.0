import React, { useCallback, useEffect, useRef, useState } from 'react';
import { FileText, History, Layers, Palette, RefreshCw } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import {
  AccountOption,
  DocumentAssetItem,
  DocumentHistoryResponse,
  DocumentSectionLibraryItem,
  DocumentTemplateItem,
  DocumentThemeItem,
  DocumentVariableCatalog,
} from '../types';
import { ComposerToolbar } from './documentStudio/ComposerToolbar';
import { HistoryTab } from './documentStudio/HistoryTab';
import { NewTemplateModal } from './documentStudio/NewTemplateModal';
import { PreviewPane } from './documentStudio/PreviewPane';
import { LibrarySectionModal, SectionLibraryTab } from './documentStudio/SectionLibraryTab';
import { SectionsComposer } from './documentStudio/SectionsComposer';
import { StudioTab } from './documentStudio/studioModel';
import { ThemesTab } from './documentStudio/ThemesTab';
import { useAssetUpload } from './documentStudio/useAssetUpload';
import { useLivePreview } from './documentStudio/useLivePreview';
import { useSectionLibrary } from './documentStudio/useSectionLibrary';
import { useTemplateComposer } from './documentStudio/useTemplateComposer';
import { useThemeForm } from './documentStudio/useThemeForm';
import { useVariablePicker } from './documentStudio/useVariablePicker';
import { VariableChipsCard } from './documentStudio/VariableChipsCard';

interface DocumentStudioPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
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
  const [showNewTemplateModal, setShowNewTemplateModal] = useState(false);

  const composer = useTemplateComposer(templates, setTemplates, onToast);
  const { loadTemplateIntoComposer, selectedTemplateId } = composer;
  const preview = useLivePreview({
    templateId: selectedTemplateId,
    templateKey: composer.draftKey,
    schema: composer.draftSchema,
    themeId: composer.draftThemeId,
    targetApp: composer.draftTargetApp,
    enabled: activeTab === 'templates',
    onToast,
  });
  const picker = useVariablePicker(variables, composer, onToast);
  const library = useSectionLibrary(sections, setSections, onToast);
  const themeForm = useThemeForm(themes, setThemes, onToast);
  const { loadThemeIntoForm, selectedThemeId } = themeForm;
  const assetUpload = useAssetUpload(setAssets, onToast);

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

      {activeTab === 'templates' && (
        <div>
          <ComposerToolbar
            composer={composer}
            preview={preview}
            templates={templates}
            themes={themes}
            onNewTemplate={() => setShowNewTemplateModal(true)}
          />

          <div className="doc-composer-split">
            {/* LEFT PANE: SECTIONS, BLOCKS, PALETTE & VARIABLE PICKER */}
            <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
              <SectionsComposer
                composer={composer}
                sections={sections}
                variables={variables}
                assets={assets}
                registerEditableField={picker.registerEditableField}
              />
              <VariableChipsCard variables={variables} picker={picker} />
            </div>

            {/* RIGHT PANE: LIVE SPLIT-SCREEN A4 PREVIEW */}
            <PreviewPane preview={preview} accounts={accounts} draftSchema={composer.draftSchema} />
          </div>
        </div>
      )}

      {activeTab === 'sections' && <SectionLibraryTab library={library} sections={sections} />}

      {activeTab === 'themes' && (
        <ThemesTab themeForm={themeForm} assetUpload={assetUpload} themes={themes} assets={assets} />
      )}

      {activeTab === 'history' && <HistoryTab history={history} refreshHistory={refreshHistory} onToast={onToast} />}

      <NewTemplateModal
        open={showNewTemplateModal}
        onClose={() => setShowNewTemplateModal(false)}
        themes={themes}
        onCreated={(created) => {
          setTemplates((prev) => [...prev, created]);
          loadTemplateIntoComposer(created);
        }}
        onToast={onToast}
      />

      <LibrarySectionModal library={library} variables={variables} />
    </div>
  );
};
