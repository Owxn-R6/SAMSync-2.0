import React from 'react';
import { Plus, Save, Search, Trash2 } from 'lucide-react';
import { DocumentSectionLibraryItem, DocumentVariableCatalog } from '../../types';
import { SECTION_VARIANTS } from './studioModel';
import { SectionLibrary } from './useSectionLibrary';
import { Combobox } from '../../components/Combobox';

interface SectionLibraryTabProps {
  library: SectionLibrary;
  sections: DocumentSectionLibraryItem[];
}

/** Reusable section library table with search and module/variant filters. */
export const SectionLibraryTab: React.FC<SectionLibraryTabProps> = ({ library, sections }) => {
  const {
    filteredSections,
    openSectionModal,
    secSearch,
    setSecSearch,
    secModuleFilter,
    setSecModuleFilter,
    sectionModules,
    secVariantFilter,
    setSecVariantFilter,
    handleDeleteLibrarySection,
  } = library;
  return (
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
        <Combobox aria-label="Filter sections by module"
          value={secModuleFilter}
          onChange={(e) => setSecModuleFilter(e.target.value)}
          style={{ width: 200 }}
        >
          {sectionModules.map((m) => (
            <option key={m} value={m}>
              Module: {m}
            </option>
          ))}
        </Combobox>
        <Combobox aria-label="Filter sections by variant"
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
        </Combobox>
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
                    <button aria-label={`Delete ${sec.title}`}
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
  );
};

interface LibrarySectionModalProps {
  library: SectionLibrary;
  variables: DocumentVariableCatalog | null;
}

/** Create / edit a reusable library section. */
export const LibrarySectionModal: React.FC<LibrarySectionModalProps> = ({ library, variables }) => {
  const {
    showSectionModal,
    setShowSectionModal,
    editingSection,
    handleSaveLibrarySection,
    secFormTitle,
    setSecFormTitle,
    secFormKey,
    setSecFormKey,
    secFormModule,
    setSecFormModule,
    secFormVariant,
    setSecFormVariant,
    secFormLegacyTag,
    setSecFormLegacyTag,
    secFormSortOrder,
    setSecFormSortOrder,
    secFormWhenFlag,
    setSecFormWhenFlag,
    secFormDesc,
    setSecFormDesc,
    secFormBlocksJson,
    setSecFormBlocksJson,
  } = library;
  if (!showSectionModal) return null;
  return (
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
              <Combobox aria-label="Variant" value={secFormVariant} onChange={(e) => setSecFormVariant(e.target.value)}>
                {SECTION_VARIANTS.map((v) => (
                  <option key={v} value={v}>
                    {v}
                  </option>
                ))}
              </Combobox>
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
              <Combobox aria-label="Visibility Flag" value={secFormWhenFlag} onChange={(e) => setSecFormWhenFlag(e.target.value)}>
                <option value="">Always visible</option>
                {(variables?.flags ?? []).map((f) => (
                  <option key={f.key} value={f.key}>
                    {f.key}
                  </option>
                ))}
              </Combobox>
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
  );
};
