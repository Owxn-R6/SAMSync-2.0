import React, { useMemo, useState } from 'react';
import { ArrowLeft, ArrowRight, Copy, LayoutGrid, Plus, Trash2 } from 'lucide-react';
import { Combobox } from './Combobox';
import {
  Aggregation,
  ColorPalette,
  DATASET_OPTIONS,
  DatasetKey,
  makeWidgetId,
  PageLayoutConfig,
  ROUTE_SECTIONS,
  VISUAL_TYPES,
  VisualType,
  VisualWidgetConfig,
  WIDGET_PRESETS,
  WidgetFilter,
  WidgetSpan,
} from './pageLayoutTypes';

interface PageLayoutDesignerProps {
  value: PageLayoutConfig;
  onChange: (next: PageLayoutConfig) => void;
  routePath?: string;
}

const MiniVisualPreview: React.FC<{ type: VisualType }> = ({ type }) => {
  switch (type) {
    case 'kpi':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <rect x="4" y="4" width="112" height="36" rx="6" fill="var(--surface-raised)" />
          <text x="14" y="25" fontSize="14" fontWeight="700" fill="var(--accent)">142</text>
          <text x="14" y="35" fontSize="7" fill="var(--muted)">headline metric</text>
        </svg>
      );
    case 'bar':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <rect x="12" y="22" width="14" height="16" rx="2" fill="#6628d9" />
          <rect x="34" y="10" width="14" height="28" rx="2" fill="#b8218e" />
          <rect x="56" y="16" width="14" height="22" rx="2" fill="#0ea5e9" />
          <rect x="78" y="6" width="14" height="32" rx="2" fill="#16a34a" />
          <rect x="100" y="20" width="14" height="18" rx="2" fill="#d97706" />
        </svg>
      );
    case 'horizontal-bar':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <rect x="8" y="7" width="96" height="6" rx="3" fill="#6628d9" />
          <rect x="8" y="19" width="70" height="6" rx="3" fill="#0ea5e9" />
          <rect x="8" y="31" width="46" height="6" rx="3" fill="#16a34a" />
        </svg>
      );
    case 'stacked-bar':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <rect x="16" y="24" width="18" height="14" fill="#6628d9" />
          <rect x="16" y="12" width="18" height="12" fill="#b8218e" />
          <rect x="48" y="20" width="18" height="18" fill="#6628d9" />
          <rect x="48" y="6" width="18" height="14" fill="#0ea5e9" />
          <rect x="80" y="26" width="18" height="12" fill="#6628d9" />
          <rect x="80" y="14" width="18" height="12" fill="#16a34a" />
        </svg>
      );
    case 'donut':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <circle cx="42" cy="22" r="14" fill="none" stroke="#6628d9" strokeWidth="6" strokeDasharray="44 88" />
          <circle cx="42" cy="22" r="14" fill="none" stroke="#16a34a" strokeWidth="6" strokeDasharray="28 88" strokeDashoffset="-44" />
          <circle cx="42" cy="22" r="14" fill="none" stroke="#d97706" strokeWidth="6" strokeDasharray="16 88" strokeDashoffset="-72" />
          <rect x="68" y="12" width="38" height="4" rx="2" fill="var(--border-strong)" />
          <rect x="68" y="20" width="28" height="4" rx="2" fill="var(--border-strong)" />
          <rect x="68" y="28" width="34" height="4" rx="2" fill="var(--border-strong)" />
        </svg>
      );
    case 'line':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <polyline points="8,34 32,24 56,28 82,12 112,16" fill="none" stroke="#6628d9" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round" />
          <circle cx="8" cy="34" r="2.5" fill="#6628d9" />
          <circle cx="32" cy="24" r="2.5" fill="#6628d9" />
          <circle cx="56" cy="28" r="2.5" fill="#6628d9" />
          <circle cx="82" cy="12" r="2.5" fill="#6628d9" />
          <circle cx="112" cy="16" r="2.5" fill="#6628d9" />
        </svg>
      );
    case 'area':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <polygon points="8,38 8,32 32,22 56,26 82,10 112,18 112,38" fill="#6628d9" opacity="0.22" />
          <polyline points="8,32 32,22 56,26 82,10 112,18" fill="none" stroke="#6628d9" strokeWidth="2" />
        </svg>
      );
    case 'gauge':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <path d="M 32 36 A 28 28 0 0 1 88 36" fill="none" stroke="var(--surface-raised)" strokeWidth="7" strokeLinecap="round" />
          <path d="M 32 36 A 28 28 0 0 1 78 15" fill="none" stroke="#16a34a" strokeWidth="7" strokeLinecap="round" />
        </svg>
      );
    case 'topology':
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <rect x="44" y="3" width="32" height="9" rx="2" fill="#0ea5e9" opacity="0.85" />
          <line x1="60" y1="12" x2="60" y2="17" stroke="var(--border-strong)" strokeWidth="1.5" />
          <rect x="14" y="17" width="28" height="9" rx="2" fill="#6628d9" opacity="0.85" />
          <rect x="46" y="17" width="28" height="9" rx="2" fill="#16a34a" opacity="0.85" />
          <rect x="78" y="17" width="28" height="9" rx="2" fill="#d97706" opacity="0.85" />
          <line x1="60" y1="26" x2="60" y2="32" stroke="var(--border-strong)" strokeWidth="1.5" />
          <rect x="34" y="32" width="52" height="9" rx="2" fill="#b8218e" opacity="0.85" />
        </svg>
      );
    default:
      return (
        <svg viewBox="0 0 120 44" className="layout-mini-svg" aria-hidden="true">
          <rect x="8" y="6" width="104" height="7" rx="2" fill="var(--border-strong)" />
          <rect x="8" y="18" width="104" height="5" rx="2" fill="var(--surface-raised)" />
          <rect x="8" y="27" width="104" height="5" rx="2" fill="var(--surface-raised)" />
          <rect x="8" y="36" width="104" height="5" rx="2" fill="var(--surface-raised)" />
        </svg>
      );
  }
};

export const PageLayoutDesigner: React.FC<PageLayoutDesignerProps> = ({ value, onChange, routePath }) => {
  const [selectedId, setSelectedId] = useState<string | null>(value.widgets[0]?.id ?? null);

  const activeWidget = useMemo(
    () => value.widgets.find((w) => w.id === selectedId) ?? value.widgets[0] ?? null,
    [value.widgets, selectedId]
  );

  const routeSections = routePath ? ROUTE_SECTIONS[routePath] ?? [] : [];
  const hiddenSet = useMemo(() => new Set(value.hiddenSections ?? []), [value.hiddenSections]);

  const updateWidget = (id: string, patch: Partial<VisualWidgetConfig>) => {
    onChange({
      ...value,
      widgets: value.widgets.map((w) => (w.id === id ? { ...w, ...patch } : w)),
    });
  };

  const addWidget = (template?: Omit<VisualWidgetConfig, 'id'>) => {
    const newWidget: VisualWidgetConfig = template
      ? { ...template, id: makeWidgetId(), filters: template.filters ? template.filters.map((f) => ({ ...f })) : undefined }
      : {
          id: makeWidgetId(),
          title: 'New Chart',
          visualType: 'bar',
          dataset: 'accounts',
          groupBy: 'platform',
          aggregation: 'count',
          span: 6,
          palette: 'brand',
          showLegend: true,
          showValues: true,
        };
    onChange({ ...value, widgets: [...value.widgets, newWidget] });
    setSelectedId(newWidget.id);
  };

  const moveWidget = (id: string, dir: -1 | 1) => {
    const idx = value.widgets.findIndex((w) => w.id === id);
    const target = idx + dir;
    if (idx < 0 || target < 0 || target >= value.widgets.length) return;
    const next = [...value.widgets];
    const [item] = next.splice(idx, 1);
    next.splice(target, 0, item);
    onChange({ ...value, widgets: next });
  };

  const duplicateWidget = (id: string) => {
    const idx = value.widgets.findIndex((w) => w.id === id);
    if (idx < 0) return;
    const orig = value.widgets[idx];
    const copy: VisualWidgetConfig = {
      ...orig,
      id: makeWidgetId(),
      title: `${orig.title} (Copy)`,
      filters: orig.filters ? orig.filters.map((f) => ({ ...f })) : undefined,
    };
    const next = [...value.widgets];
    next.splice(idx + 1, 0, copy);
    onChange({ ...value, widgets: next });
    setSelectedId(copy.id);
  };

  const deleteWidget = (id: string) => {
    const next = value.widgets.filter((w) => w.id !== id);
    onChange({ ...value, widgets: next });
    if (selectedId === id) {
      setSelectedId(next[0]?.id ?? null);
    }
  };

  const toggleSection = (key: string) => {
    const next = new Set(hiddenSet);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    onChange({ ...value, hiddenSections: Array.from(next) });
  };

  const activeDataset = activeWidget
    ? DATASET_OPTIONS.find((d) => d.key === activeWidget.dataset) ?? DATASET_OPTIONS[0]
    : DATASET_OPTIONS[0];
  const activeFilter: WidgetFilter | undefined = activeWidget?.filters?.[0];

  const updateActiveFilter = (patch: Partial<WidgetFilter> | null) => {
    if (!activeWidget) return;
    if (!patch) {
      updateWidget(activeWidget.id, { filters: [] });
      return;
    }
    const base: WidgetFilter = activeFilter ?? {
      field: activeDataset.dimensions[0]?.key ?? 'platform',
      op: 'eq',
      value: '',
    };
    const merged = { ...base, ...patch };
    updateWidget(activeWidget.id, { filters: [merged] });
  };

  return (
    <div className="layout-designer">
      <div className="layout-designer-head">
        <div className="layout-designer-title">
          <LayoutGrid size={15} aria-hidden="true" />
          <span>Layout, Charts &amp; Diagrams</span>
        </div>
        <button type="button" className="btn btn-sm btn-primary" onClick={() => addWidget()}>
          <Plus size={13} aria-hidden="true" />
          <span>Add Chart / Diagram</span>
        </button>
      </div>

      <div className="form-grid" style={{ marginBottom: 10 }}>
        <div className="field">
          <label>Grid Columns</label>
          <Combobox
            aria-label="Grid Columns"
            value={String(value.columns ?? 3)}
            onChange={(e) => onChange({ ...value, columns: Number(e.target.value) as 1 | 2 | 3 })}
          >
            <option value="1">1 column</option>
            <option value="2">2 columns</option>
            <option value="3">3 columns (default)</option>
          </Combobox>
        </div>
        <div className="field">
          <label>Density</label>
          <Combobox
            aria-label="Density"
            value={value.density ?? 'standard'}
            onChange={(e) => onChange({ ...value, density: e.target.value === 'compact' ? 'compact' : 'standard' })}
          >
            <option value="standard">Standard</option>
            <option value="compact">Compact</option>
          </Combobox>
        </div>
        <div className="field">
          <label>Visual Placement</label>
          <Combobox
            aria-label="Visual Placement"
            value={value.placement ?? 'top'}
            onChange={(e) => onChange({ ...value, placement: e.target.value === 'bottom' ? 'bottom' : 'top' })}
          >
            <option value="top">Top of page</option>
            <option value="bottom">Below banner text</option>
          </Combobox>
        </div>
      </div>

      {routeSections.length > 0 && (
        <div className="layout-sections-box">
          <div className="layout-sublabel">Built-in Sections</div>
          {routeSections.map((sec) => {
            const visible = !hiddenSet.has(sec.key);
            return (
              <label key={sec.key} className="layout-toggle-row">
                <input type="checkbox" checked={visible} onChange={() => toggleSection(sec.key)} />
                <span>Show {sec.label}</span>
              </label>
            );
          })}
        </div>
      )}

      <div className="layout-presets">
        <span className="layout-sublabel">Quick presets:</span>
        {WIDGET_PRESETS.map((preset) => (
          <button
            key={preset.label}
            type="button"
            className="btn btn-sm"
            onClick={() => addWidget(preset.widget)}
          >
            + {preset.label}
          </button>
        ))}
      </div>

      {value.widgets.length === 0 ? (
        <div className="layout-empty">
          No custom charts or diagrams attached to this page yet. Use a quick preset or click <strong>Add Chart / Diagram</strong>.
        </div>
      ) : (
        <div className="layout-canvas-wrap">
          <div className="layout-canvas-grid" role="list" aria-label="Configured page widgets">
            {value.widgets.map((w, idx) => {
              const isSelected = activeWidget?.id === w.id;
              return (
                <div
                  key={w.id}
                  role="listitem"
                  className={`layout-widget-card ${isSelected ? 'selected' : ''}`}
                  style={{ gridColumn: `span ${w.span || 6}` }}
                  onClick={() => setSelectedId(w.id)}
                >
                  <div className="layout-widget-top">
                    <div style={{ minWidth: 0 }}>
                      <div className="layout-widget-title">{w.title || 'Untitled visual'}</div>
                      <div className="layout-widget-meta">
                        {VISUAL_TYPES.find((v) => v.key === w.visualType)?.label ?? w.visualType} · {w.dataset}
                      </div>
                    </div>
                    <div className="layout-widget-actions" onClick={(e) => e.stopPropagation()}>
                      <button
                        type="button"
                        className="btn btn-sm"
                        disabled={idx === 0}
                        aria-label={`Move ${w.title} earlier`}
                        onClick={() => moveWidget(w.id, -1)}
                      >
                        <ArrowLeft size={12} aria-hidden="true" />
                      </button>
                      <button
                        type="button"
                        className="btn btn-sm"
                        disabled={idx === value.widgets.length - 1}
                        aria-label={`Move ${w.title} later`}
                        onClick={() => moveWidget(w.id, 1)}
                      >
                        <ArrowRight size={12} aria-hidden="true" />
                      </button>
                      <button
                        type="button"
                        className="btn btn-sm"
                        aria-label={`Duplicate ${w.title}`}
                        onClick={() => duplicateWidget(w.id)}
                      >
                        <Copy size={12} aria-hidden="true" />
                      </button>
                      <button
                        type="button"
                        className="btn btn-sm btn-danger"
                        aria-label={`Delete ${w.title}`}
                        onClick={() => deleteWidget(w.id)}
                      >
                        <Trash2 size={12} aria-hidden="true" />
                      </button>
                    </div>
                  </div>
                  <MiniVisualPreview type={w.visualType} />
                  <div className="layout-span-bar" onClick={(e) => e.stopPropagation()}>
                    {([4, 6, 8, 12] as WidgetSpan[]).map((sp) => (
                      <button
                        key={sp}
                        type="button"
                        className={`btn btn-sm ${w.span === sp ? 'btn-primary' : ''}`}
                        onClick={() => updateWidget(w.id, { span: sp })}
                      >
                        {sp === 4 ? '1/3' : sp === 6 ? '1/2' : sp === 8 ? '2/3' : 'Full'}
                      </button>
                    ))}
                  </div>
                </div>
              );
            })}
          </div>

          {activeWidget && (
            <div className="layout-inspector">
              <div className="layout-sublabel" style={{ marginBottom: 8 }}>
                Widget Inspector — {activeWidget.title || 'Untitled visual'}
              </div>
              <div className="form-grid">
                <div className="field">
                  <label>Widget Title</label>
                  <input
                    aria-label="Widget Title"
                    type="text"
                    value={activeWidget.title}
                    onChange={(e) => updateWidget(activeWidget.id, { title: e.target.value })}
                  />
                </div>
                <div className="field">
                  <label>Subtitle</label>
                  <input
                    aria-label="Widget Subtitle"
                    type="text"
                    value={activeWidget.subtitle ?? ''}
                    placeholder="Optional caption"
                    onChange={(e) => updateWidget(activeWidget.id, { subtitle: e.target.value || undefined })}
                  />
                </div>
                <div className="field">
                  <label>Visual Type</label>
                  <Combobox
                    aria-label="Visual Type"
                    value={activeWidget.visualType}
                    onChange={(e) => updateWidget(activeWidget.id, { visualType: e.target.value as VisualType })}
                  >
                    {VISUAL_TYPES.map((vt) => (
                      <option key={vt.key} value={vt.key}>{vt.label}</option>
                    ))}
                  </Combobox>
                </div>
                <div className="field">
                  <label>Dataset</label>
                  <Combobox
                    aria-label="Dataset"
                    value={activeWidget.dataset}
                    onChange={(e) => {
                      const nextKey = e.target.value as DatasetKey;
                      const ds = DATASET_OPTIONS.find((d) => d.key === nextKey) ?? DATASET_OPTIONS[0];
                      updateWidget(activeWidget.id, {
                        dataset: nextKey,
                        groupBy: ds.dimensions[0]?.key,
                        seriesBy: undefined,
                        valueField: ds.measures[0]?.key,
                        filters: [],
                      });
                    }}
                  >
                    {DATASET_OPTIONS.map((ds) => (
                      <option key={ds.key} value={ds.key}>{ds.label}</option>
                    ))}
                  </Combobox>
                </div>
                <div className="field">
                  <label>Group By</label>
                  <Combobox
                    aria-label="Group By"
                    value={activeWidget.groupBy ?? ''}
                    onChange={(e) => updateWidget(activeWidget.id, { groupBy: e.target.value || undefined })}
                  >
                    <option value="">(None / total)</option>
                    {activeDataset.dimensions.map((dim) => (
                      <option key={dim.key} value={dim.key}>{dim.label}</option>
                    ))}
                  </Combobox>
                </div>
                {activeWidget.visualType === 'stacked-bar' && (
                  <div className="field">
                    <label>Series By</label>
                    <Combobox
                      aria-label="Series By"
                      value={activeWidget.seriesBy ?? ''}
                      onChange={(e) => updateWidget(activeWidget.id, { seriesBy: e.target.value || undefined })}
                    >
                      <option value="">(None)</option>
                      {activeDataset.dimensions.map((dim) => (
                        <option key={dim.key} value={dim.key}>{dim.label}</option>
                      ))}
                    </Combobox>
                  </div>
                )}
                <div className="field">
                  <label>Aggregation</label>
                  <Combobox
                    aria-label="Aggregation"
                    value={activeWidget.aggregation}
                    onChange={(e) => updateWidget(activeWidget.id, { aggregation: e.target.value as Aggregation })}
                  >
                    <option value="count">Count records</option>
                    <option value="sum">Sum</option>
                    <option value="avg">Average</option>
                    <option value="min">Minimum</option>
                    <option value="max">Maximum</option>
                  </Combobox>
                </div>
                {activeDataset.measures.length > 0 && activeWidget.aggregation !== 'count' && (
                  <div className="field">
                    <label>Value Measure</label>
                    <Combobox
                      aria-label="Value Measure"
                      value={activeWidget.valueField ?? activeDataset.measures[0]?.key ?? ''}
                      onChange={(e) => updateWidget(activeWidget.id, { valueField: e.target.value || undefined })}
                    >
                      {activeDataset.measures.map((m) => (
                        <option key={m.key} value={m.key}>{m.label}</option>
                      ))}
                    </Combobox>
                  </div>
                )}
                <div className="field">
                  <label>Sort Order</label>
                  <Combobox
                    aria-label="Sort Order"
                    value={activeWidget.sortBy ?? 'value-desc'}
                    onChange={(e) =>
                      updateWidget(activeWidget.id, {
                        sortBy: e.target.value as VisualWidgetConfig['sortBy'],
                      })
                    }
                  >
                    <option value="value-desc">Highest first</option>
                    <option value="value-asc">Lowest first</option>
                    <option value="label-asc">Label A–Z</option>
                  </Combobox>
                </div>
                <div className="field">
                  <label>Top N</label>
                  <input
                    aria-label="Top N"
                    type="number"
                    min={1}
                    max={50}
                    placeholder="All"
                    value={activeWidget.topN ?? ''}
                    onChange={(e) =>
                      updateWidget(activeWidget.id, {
                        topN: e.target.value ? Math.max(1, Math.min(50, Number(e.target.value))) : undefined,
                      })
                    }
                  />
                </div>
                <div className="field">
                  <label>Colour Palette</label>
                  <Combobox
                    aria-label="Colour Palette"
                    value={activeWidget.palette ?? 'brand'}
                    onChange={(e) => updateWidget(activeWidget.id, { palette: e.target.value as ColorPalette })}
                  >
                    <option value="brand">Brand (Purple/Magenta)</option>
                    <option value="rag">RAG (Green/Amber/Red)</option>
                    <option value="cool">Cool (Blue/Teal)</option>
                    <option value="warm">Warm (Red/Amber)</option>
                    <option value="vivid">Vivid</option>
                  </Combobox>
                </div>
                {activeWidget.visualType === 'gauge' && (
                  <div className="field">
                    <label>Target Value</label>
                    <input
                      aria-label="Target Value"
                      type="number"
                      min={1}
                      value={activeWidget.targetValue ?? 100}
                      onChange={(e) =>
                        updateWidget(activeWidget.id, {
                          targetValue: e.target.value ? Number(e.target.value) : 100,
                        })
                      }
                    />
                  </div>
                )}
              </div>

              <div className="form-grid" style={{ marginTop: 10 }}>
                <div className="field">
                  <label>Filter Field</label>
                  <Combobox
                    aria-label="Filter Field"
                    value={activeFilter?.field ?? ''}
                    onChange={(e) =>
                      e.target.value
                        ? updateActiveFilter({ field: e.target.value })
                        : updateActiveFilter(null)
                    }
                  >
                    <option value="">(No filter)</option>
                    {activeDataset.dimensions.map((dim) => (
                      <option key={dim.key} value={dim.key}>{dim.label}</option>
                    ))}
                  </Combobox>
                </div>
                {activeFilter?.field && (
                  <>
                    <div className="field">
                      <label>Operator</label>
                      <Combobox
                        aria-label="Filter Operator"
                        value={activeFilter.op}
                        onChange={(e) =>
                          updateActiveFilter({ op: e.target.value as WidgetFilter['op'] })
                        }
                      >
                        <option value="eq">Equals</option>
                        <option value="neq">Not equal</option>
                        <option value="contains">Contains</option>
                      </Combobox>
                    </div>
                    <div className="field">
                      <label>Filter Value</label>
                      <input
                        aria-label="Filter Value"
                        type="text"
                        value={activeFilter.value}
                        placeholder="e.g. Open"
                        onChange={(e) => updateActiveFilter({ value: e.target.value })}
                      />
                    </div>
                  </>
                )}
              </div>

              <div style={{ display: 'flex', gap: 16, marginTop: 10, fontSize: 12.5 }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                  <input
                    type="checkbox"
                    checked={activeWidget.showLegend !== false}
                    onChange={(e) => updateWidget(activeWidget.id, { showLegend: e.target.checked })}
                  />
                  Show legend
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                  <input
                    type="checkbox"
                    checked={activeWidget.showValues !== false}
                    onChange={(e) => updateWidget(activeWidget.id, { showValues: e.target.checked })}
                  />
                  Show values
                </label>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  );
};
