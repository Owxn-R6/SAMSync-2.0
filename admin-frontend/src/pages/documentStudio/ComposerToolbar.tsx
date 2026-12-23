import React from 'react';
import { CheckCircle2, Copy, Download, Plus, Save, Trash2 } from 'lucide-react';
import { DocumentTemplateItem, DocumentThemeItem } from '../../types';
import { DOCUMENT_TYPES, TARGET_APPS } from './studioModel';
import { TemplateComposer } from './useTemplateComposer';
import { LivePreview } from './useLivePreview';

interface ComposerToolbarProps {
  composer: TemplateComposer;
  preview: LivePreview;
  templates: DocumentTemplateItem[];
  themes: DocumentThemeItem[];
  onNewTemplate: () => void;
}

/** Template picker, template actions, and the metadata & page settings panel. */
export const ComposerToolbar: React.FC<ComposerToolbarProps> = ({ composer, preview, templates, themes, onNewTemplate }) => {
  const {
    selectedTemplateId,
    selectedTemplate,
    loadTemplateIntoComposer,
    dirty,
    setDirty,
    showPageSettings,
    setShowPageSettings,
    savingTemplate,
    handleSaveTemplate,
    handlePublishTemplate,
    handleCloneTemplate,
    handleDeleteTemplate,
    draftName,
    setDraftName,
    draftKey,
    setDraftKey,
    draftDocType,
    setDraftDocType,
    draftTargetApp,
    setDraftTargetApp,
    draftThemeId,
    setDraftThemeId,
    draftDescription,
    setDraftDescription,
    draftIsDefault,
    setDraftIsDefault,
    draftSchema,
    mutateSchema,
  } = composer;
  const { pdfDownloading, handleDownloadTestPdf } = preview;
  return (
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
          <button type="button" className="btn btn-sm" onClick={() => onNewTemplate()}>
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
  );
};
