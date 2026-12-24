import React, { useState } from 'react';
import { Plus } from 'lucide-react';
import { adminApi, ApiError } from '../../api/adminApi';
import { DocumentTemplateItem, DocumentThemeItem } from '../../types';
import { createDefaultBlock, defaultPageSettings, DOCUMENT_TYPES, makeId, TARGET_APPS } from './studioModel';
import { appLabel } from '../../utils/appLabel';
import { Combobox } from '../../components/Combobox';

interface NewTemplateModalProps {
  open: boolean;
  onClose: () => void;
  themes: DocumentThemeItem[];
  onCreated: (created: DocumentTemplateItem) => void;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

/** Creates a draft template with a cover page and TOC. Stays mounted so the form keeps its values between openings. */
export const NewTemplateModal: React.FC<NewTemplateModalProps> = ({ open, onClose, themes, onCreated, onToast }) => {
  const [newTplName, setNewTplName] = useState('');
  const [newTplType, setNewTplType] = useState(DOCUMENT_TYPES[0]);
  const [newTplApp, setNewTplApp] = useState('samsync');
  const [newTplDesc, setNewTplDesc] = useState('');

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
      onCreated(created);
      onClose();
      setNewTplName('');
      setNewTplDesc('');
      onToast(`Created draft template "${created.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Create template failed.', 'error');
    }
  };

  if (!open) return null;
  return (
    <div className="modal-backdrop" data-dismiss onClick={() => onClose()}>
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
              <Combobox aria-label="Document Type" value={newTplType} onChange={(e) => setNewTplType(e.target.value)}>
                {DOCUMENT_TYPES.map((dt) => (
                  <option key={dt} value={dt}>
                    {dt}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="field">
              <label>Target App</label>
              <Combobox aria-label="Target App" value={newTplApp} onChange={(e) => setNewTplApp(e.target.value)}>
                {TARGET_APPS.map((a) => (
                  <option key={a} value={a}>
                    {appLabel(a)}
                  </option>
                ))}
              </Combobox>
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
            <button type="button" className="btn" onClick={() => onClose()}>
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
  );
};
