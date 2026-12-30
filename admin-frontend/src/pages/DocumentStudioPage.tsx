import { LockedNotice } from '../components/LiveLock';
import { isLockedError } from '../hooks/useDataMode';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import { FileText, History, Layers, Palette, RefreshCw, Scale } from 'lucide-react';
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
import { ClauseLibraryTab } from './documentStudio/ClauseLibraryTab';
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
import { TabPanel, Tabs } from '../components/Tabs';
import { useTabParam } from '../hooks/useTabParam';

interface DocumentStudioPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

// Issue #784: customer names and past documents are left out while live data is locked
const noHistory: DocumentHistoryResponse = { snapshots: [], generatedFiles: [] };
const unlessLocked = <T,>(empty: T) => (e: unknown): T => {
  if (isLockedError(e)) return empty;
  throw e;
};

export const DocumentStudioPage: React.FC<DocumentStudioPageProps> = ({ onToast }) => {
  const [activeTab, setActiveTab] = useTabParam<StudioTab>(['templates', 'sections', 'themes', 'history', 'clauses']);
  const [loading, setLoading] = useState(true);

  // Core catalog & data
  const [variables, setVariables] = useState<DocumentVariableCatalog | null>(null);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [themes, setThemes] = useState<DocumentThemeItem[]>([]);
  const [assets, setAssets] = useState<DocumentAssetItem[]>([]);
  const [sections, setSections] = useState<DocumentSectionLibraryItem[]>([]);
  const [templates, setTemplates] = useState<DocumentTemplateItem[]>([]);
  const [history, setHistory] = useState<DocumentHistoryResponse>(noHistory);
  const [historyLocked, setHistoryLocked] = useState(false);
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
        adminApi.get<{ accounts: AccountOption[] }>('/api/document-studio/accounts').catch(unlessLocked({ accounts: [] as AccountOption[] })),
        adminApi.get<{ themes: DocumentThemeItem[] }>('/api/document-studio/themes'),
        adminApi.get<{ assets: DocumentAssetItem[] }>('/api/document-studio/assets'),
        adminApi.get<{ sections: DocumentSectionLibraryItem[] }>('/api/document-studio/sections'),
        adminApi.get<{ templates: DocumentTemplateItem[] }>('/api/document-studio/templates'),
        adminApi.get<DocumentHistoryResponse>('/api/document-studio/history').catch(unlessLocked(noHistory)),
      ])
        .then(([varsRes, acctsRes, themesRes, assetsRes, secRes, tplRes, histRes]) => {
          setVariables(varsRes);
          setAccounts(acctsRes.accounts ?? []);
          setThemes(themesRes.themes ?? []);
          setAssets(assetsRes.assets ?? []);
          setSections(secRes.sections ?? []);
          setTemplates(tplRes.templates ?? []);
          setHistory(histRes);
          setHistoryLocked(histRes === noHistory);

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
      const histRes = await adminApi.get<DocumentHistoryResponse>('/api/document-studio/history').catch(unlessLocked(noHistory));
      setHistory(histRes);
      setHistoryLocked(histRes === noHistory);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to refresh history.', 'error');
    }
  };

  useEffect(() => {
    if (activeTab !== 'history') return;
    adminApi
      .get<DocumentHistoryResponse>('/api/document-studio/history')
      .catch(unlessLocked(noHistory))
      .then((h) => {
        setHistory(h);
        setHistoryLocked(h === noHistory);
      })
      .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to refresh history.', 'error'));
  }, [activeTab, onToast]);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Document Studio</h1>
          <p>
            Build the templates for healthchecks, buildsheets, consultancy reports and ORBIT QBRs, with a live
            A4 preview, reusable sections, brand themes and images.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn" onClick={() => void loadAll(selectedTemplateId)}>
            <RefreshCw size={14} />
            <span>Reload Studio</span>
          </button>
        </div>
      </div>

      <Tabs
        label="Document Studio"
        active={activeTab}
        onChange={setActiveTab}
        tabs={[
          { id: 'templates', label: <><FileText size={14} className="tab-icon" />Templates Visual Composer ({templates.length})</> },
          { id: 'sections', label: <><Layers size={14} className="tab-icon" />Reusable Section Library ({sections.length})</> },
          { id: 'themes', label: <><Palette size={14} className="tab-icon" />Brand Themes &amp; Assets ({themes.length} / {assets.length})</> },
          { id: 'history', label: <><History size={14} className="tab-icon" />Generated Artifacts &amp; History ({history.snapshots.length})</> },
          { id: 'clauses', label: <><Scale size={14} className="tab-icon" />SOW Clause Library</> },
        ]}
      />

      {loading && <div className="banner banner-info">Loading Document Studio catalog...</div>}

      <TabPanel tab={activeTab}>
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

      {activeTab === 'history' && (historyLocked ? <LockedNotice /> : <HistoryTab history={history} refreshHistory={refreshHistory} onToast={onToast} />)}

      {activeTab === 'clauses' && <ClauseLibraryTab />}

      </TabPanel>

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
