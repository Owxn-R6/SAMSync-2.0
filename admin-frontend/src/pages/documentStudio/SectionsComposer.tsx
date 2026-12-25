import React, { useState } from 'react';
import { ArrowDown, ArrowUp, GripVertical, Plus, Trash2 } from 'lucide-react';
import { DocumentAssetItem, DocumentSectionLibraryItem, DocumentVariableCatalog } from '../../types';
import { BlockPropertyEditor } from './BlockPropertyEditor';
import { BLOCK_PALETTE } from './studioModel';
import { TemplateComposer } from './useTemplateComposer';
import { RegisterEditableField } from './useVariablePicker';
import { Combobox } from '../../components/Combobox';

interface SectionsComposerProps {
  composer: TemplateComposer;
  sections: DocumentSectionLibraryItem[];
  variables: DocumentVariableCatalog | null;
  assets: DocumentAssetItem[];
  registerEditableField: RegisterEditableField;
}

/** The draft's sections and blocks: reorder (buttons or drag), visibility rules, block palette and block editor. */
export const SectionsComposer: React.FC<SectionsComposerProps> = ({
  composer,
  sections,
  variables,
  assets,
  registerEditableField,
}) => {
  const {
    draftSchema,
    insertLibrarySectionKey,
    setInsertLibrarySectionKey,
    addSectionFromLibrary,
    addBlankSection,
    selectedSectionIdx,
    setSelectedSectionIdx,
    selectedBlockIdx,
    setSelectedBlockIdx,
    moveSection,
    removeSection,
    updateSectionAt,
    addBlockToCurrentSection,
    moveBlock,
    removeBlock,
    updateBlockAt,
  } = composer;
  const [dragSectionIdx, setDragSectionIdx] = useState<number | null>(null);
  const [dragBlockIdx, setDragBlockIdx] = useState<number | null>(null);
  return (
    <div className="card">
      <div className="card-header">
        <h2 className="card-title">Sections & Blocks ({draftSchema.sections.length})</h2>
        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
          <Combobox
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
          </Combobox>
          <button
            type="button"
            className="btn btn-sm"
            disabled={!insertLibrarySectionKey}
            onClick={() => addSectionFromLibrary(sections)}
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
                        <Combobox aria-label="When Flag"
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
                        </Combobox>
                      </div>
                      <div className="field">
                        <label>Collection Min-Rows Guard</label>
                        <Combobox aria-label="Collection Min-Rows Guard"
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
                        </Combobox>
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
                              <button aria-label="Move block up"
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
                              <button aria-label="Move block down"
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
                              <button aria-label="Remove block"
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
  );
};
