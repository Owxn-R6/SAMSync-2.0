import React from 'react';
import { Plus, Trash2 } from 'lucide-react';
import {
  DocumentAssetItem,
  DocumentBlock,
  DocumentVariableCatalog,
  RepeatingTableColumn,
} from '../../types';
import { Combobox } from '../../components/Combobox';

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

export const BlockPropertyEditor: React.FC<BlockPropertyEditorProps> = ({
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
            <Combobox aria-label="Logo Asset Key"
              value={block.logoAssetKey ?? ''}
              onChange={(e) => onChange({ ...block, logoAssetKey: e.target.value })}
            >
              <option value="softcat-logo">softcat-logo (Default)</option>
              {assets.map((a) => (
                <option key={a.id} value={a.assetKey}>
                  {a.name} ({a.assetKey})
                </option>
              ))}
            </Combobox>
          </div>
          <div className="field">
            <label>Background Asset Key</label>
            <Combobox aria-label="Background Asset Key"
              value={block.backgroundAssetKey ?? ''}
              onChange={(e) => onChange({ ...block, backgroundAssetKey: e.target.value })}
            >
              <option value="softcat-cover-bg">softcat-cover-bg (Default)</option>
              {assets.map((a) => (
                <option key={a.id} value={a.assetKey}>
                  {a.name} ({a.assetKey})
                </option>
              ))}
            </Combobox>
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
            <button aria-label="Remove this pair"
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
              <button aria-label="Remove this row"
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
            <Combobox aria-label="Data Collection Path"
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
            </Combobox>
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
                <button aria-label="Remove this column"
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
            <button aria-label="Remove this item"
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
