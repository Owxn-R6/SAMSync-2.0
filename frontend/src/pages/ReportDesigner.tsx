import React, { useEffect, useMemo, useState } from 'react';
import {
  ArrowLeft,
  ArrowRight,
  Copy,
  Download,
  Edit3,
  Eye,
  Filter,
  Plus,
  Save,
  Trash2,
  X,
} from 'lucide-react';
import { apiJson, fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { Combobox } from '../components/Combobox';
import { DashboardWidgetGrid } from '../components/charts/DashboardWidgetGrid';
import {
  type Aggregation,
  type ColorPalette,
  type CrossFilterState,
  type CustomReportDefinition,
  type DatasetKey,
  type ReportPageConfig,
  VISUAL_TYPE_META,
  type VisualType,
  type VisualWidgetConfig,
  type WidgetFilter,
  type WidgetSpan,
} from '../components/charts/chartTypes';
import {
  type DataBundle,
  DATASET_CATALOG,
  type GlobalSlicers,
  runVisualQuery,
  STARTER_REPORT_TEMPLATES,
} from '../components/charts/dataQueryEngine';
import type { EstateHealthResponse } from '../types';
import { escapeCsvCell } from '../utils/csv';
import { confirmDialog } from '../components/confirmDialog';

interface ApiCustomReportDto {
  id: string;
  name: string;
  description: string;
  visibility: string;
  pagesJson: string;
  createdByUserId?: string | null;
  createdByName?: string;
  updatedByName?: string;
  createdAt?: string;
  updatedAt?: string;
  canEdit?: boolean;
}

function makeId(prefix: string): string {
  return `${prefix}-${Math.random().toString(36).slice(2, 9)}`;
}

function clonePages(pages: ReportPageConfig[]): ReportPageConfig[] {
  return pages.map((p) => ({
    ...p,
    widgets: p.widgets.map((w) => ({
      ...w,
      filters: w.filters ? w.filters.map((f) => ({ ...f })) : undefined,
    })),
  }));
}

function cloneReport(tpl: CustomReportDefinition, overrides?: Partial<CustomReportDefinition>): CustomReportDefinition {
  return {
    ...tpl,
    pages: clonePages(tpl.pages),
    ...overrides,
  };
}

function parsePagesJson(raw?: string | null): ReportPageConfig[] {
  if (!raw || !raw.trim()) return [{ id: makeId('pg'), title: 'Page 1', widgets: [] }];
  try {
    const parsed = JSON.parse(raw) as unknown;
    if (Array.isArray(parsed) && parsed.length > 0) {
      return parsed.map((p, idx) => {
        const obj = p as Partial<ReportPageConfig>;
        return {
          id: typeof obj.id === 'string' && obj.id ? obj.id : makeId('pg'),
          title: typeof obj.title === 'string' && obj.title.trim() ? obj.title : `Page ${idx + 1}`,
          description: typeof obj.description === 'string' ? obj.description : undefined,
          widgets: Array.isArray(obj.widgets) ? obj.widgets : [],
        };
      });
    }
  } catch {
    // Fall through to blank page
  }
  return [{ id: makeId('pg'), title: 'Page 1', widgets: [] }];
}

function fromApiDto(dto: ApiCustomReportDto): CustomReportDefinition {
  return {
    id: dto.id,
    name: dto.name,
    description: dto.description ?? '',
    visibility: dto.visibility === 'Personal' ? 'Personal' : 'Shared',
    pages: parsePagesJson(dto.pagesJson),
    createdByUserId: dto.createdByUserId,
    createdByName: dto.createdByName,
    updatedByName: dto.updatedByName,
    createdAt: dto.createdAt,
    updatedAt: dto.updatedAt,
    canEdit: dto.canEdit ?? true,
  };
}

const DEFAULT_SLICERS: GlobalSlicers = {
  platform: 'All',
  managed: 'all',
  hotOnly: false,
};

export const ReportDesigner: React.FC = () => {
  const { role } = useRole();
  const { accounts, cases, renewals, projects, tasks, servers } = useSamSyncData();
  const { showToast } = useToast();

  const canPersist = role !== 'ReadOnly';

  const [reports, setReports] = useState<CustomReportDefinition[]>(() =>
    STARTER_REPORT_TEMPLATES.slice(0, 3).map((t) => cloneReport(t, { canEdit: true }))
  );
  const [usingLocalOnly, setUsingLocalOnly] = useState(false);
  const [activeReport, setActiveReport] = useState<CustomReportDefinition>(() =>
    cloneReport(STARTER_REPORT_TEMPLATES[0], { id: 'draft-initial', canEdit: true })
  );
  const [activePageId, setActivePageId] = useState<string>(STARTER_REPORT_TEMPLATES[0].pages[0].id);
  const [selectedWidgetId, setSelectedWidgetId] = useState<string | null>(
    STARTER_REPORT_TEMPLATES[0].pages[0].widgets[0]?.id ?? null
  );
  const [editMode, setEditMode] = useState<boolean>(canPersist);
  const [saving, setSaving] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [newMenuOpen, setNewMenuOpen] = useState(false);
  const [renamingPageId, setRenamingPageId] = useState<string | null>(null);
  const [slicers, setSlicers] = useState<GlobalSlicers>(DEFAULT_SLICERS);
  const [crossFilter, setCrossFilter] = useState<CrossFilterState | null>(null);
  const [estate, setEstate] = useState<EstateHealthResponse | null>(null);

  useEffect(() => {
    let cancelled = false;
    apiJson<ApiCustomReportDto[]>('/custom-reports', role)
      .then((list) => {
        if (cancelled) return;
        const mapped = Array.isArray(list) ? list.map(fromApiDto) : [];
        setUsingLocalOnly(false);
        if (mapped.length > 0) {
          setReports(mapped);
          const first = cloneReport(mapped[0]);
          setActiveReport(first);
          setActivePageId(first.pages[0]?.id ?? '');
          setSelectedWidgetId(first.pages[0]?.widgets[0]?.id ?? null);
          setDirty(false);
        } else {
          setReports([]);
        }
      })
      .catch(() => {
        // Offline / local demo fallback — keep starter templates interactive
        if (!cancelled) setUsingLocalOnly(true);
      });
    return () => {
      cancelled = true;
    };
  }, [role]);

  useEffect(() => {
    let cancelled = false;
    const fallback: EstateHealthResponse = {
      generatedAt: new Date().toISOString(),
      servers,
      speEnvironments: [],
      snowAtlasTenants: [],
      snowSlmTenants: [],
    };
    fetchWithFallback<EstateHealthResponse>('/estate-health', role, fallback)
      .then((res) => {
        if (!cancelled) setEstate(res.data);
      })
      .catch(() => {
        // Keep servers-only bundle gracefully
      });
    return () => {
      cancelled = true;
    };
  }, [role, servers]);

  const bundle: DataBundle = useMemo(
    () => ({ accounts, cases, renewals, projects, tasks, servers, estate }),
    [accounts, cases, renewals, projects, tasks, servers, estate]
  );

  const activePage = useMemo(
    () => activeReport.pages.find((p) => p.id === activePageId) ?? activeReport.pages[0],
    [activeReport.pages, activePageId]
  );

  const selectedWidget = useMemo(
    () => activePage?.widgets.find((w) => w.id === selectedWidgetId) ?? null,
    [activePage, selectedWidgetId]
  );

  const canEditCurrent = canPersist && (activeReport.canEdit !== false);

  const updateReport = (updater: (prev: CustomReportDefinition) => CustomReportDefinition) => {
    setActiveReport((prev) => updater(prev));
    setDirty(true);
  };

  const updateActivePage = (updater: (page: ReportPageConfig) => ReportPageConfig) => {
    if (!activePage) return;
    updateReport((prev) => ({
      ...prev,
      pages: prev.pages.map((p) => (p.id === activePage.id ? updater(p) : p)),
    }));
  };

  const updateWidget = (id: string, patch: Partial<VisualWidgetConfig>) => {
    updateActivePage((page) => ({
      ...page,
      widgets: page.widgets.map((w) => (w.id === id ? { ...w, ...patch } : w)),
    }));
  };

  const addWidget = (visualType: VisualType = 'bar') => {
    const defaultDs: DatasetKey = visualType === 'topology' ? 'estate' : 'accounts';
    const dsMeta = DATASET_CATALOG.find((d) => d.key === defaultDs) ?? DATASET_CATALOG[0];
    const firstDim = dsMeta.fields.find((f) => f.kind === 'dimension')?.key;
    const typeLabel = VISUAL_TYPE_META.find((m) => m.key === visualType)?.label ?? 'Visual';
    const next: VisualWidgetConfig = {
      id: makeId('w'),
      title: visualType === 'topology' ? 'Estate Architecture Topology' : `New ${typeLabel}`,
      visualType,
      dataset: defaultDs,
      groupBy: visualType === 'kpi' || visualType === 'gauge' || visualType === 'topology' ? undefined : firstDim,
      aggregation: 'count',
      span: visualType === 'topology' ? 12 : visualType === 'kpi' ? 4 : 6,
      palette: visualType === 'gauge' || visualType === 'topology' ? 'rag' : 'brand',
      showLegend: true,
      showValues: true,
      targetValue: visualType === 'gauge' ? 100 : undefined,
    };
    updateActivePage((page) => ({ ...page, widgets: [...page.widgets, next] }));
    setSelectedWidgetId(next.id);
    if (canEditCurrent) setEditMode(true);
  };

  const moveWidget = (id: string, dir: -1 | 1) => {
    updateActivePage((page) => {
      const idx = page.widgets.findIndex((w) => w.id === id);
      const target = idx + dir;
      if (idx < 0 || target < 0 || target >= page.widgets.length) return page;
      const next = [...page.widgets];
      const [item] = next.splice(idx, 1);
      next.splice(target, 0, item);
      return { ...page, widgets: next };
    });
  };

  const duplicateWidget = (id: string) => {
    if (!activePage) return;
    const idx = activePage.widgets.findIndex((w) => w.id === id);
    if (idx < 0) return;
    const orig = activePage.widgets[idx];
    const copy: VisualWidgetConfig = {
      ...orig,
      id: makeId('w'),
      title: `${orig.title} (Copy)`,
      filters: orig.filters ? orig.filters.map((f) => ({ ...f })) : undefined,
    };
    updateActivePage((page) => {
      const next = [...page.widgets];
      next.splice(idx + 1, 0, copy);
      return { ...page, widgets: next };
    });
    setSelectedWidgetId(copy.id);
  };

  const deleteWidget = (id: string) => {
    updateActivePage((page) => ({
      ...page,
      widgets: page.widgets.filter((w) => w.id !== id),
    }));
    if (selectedWidgetId === id) setSelectedWidgetId(null);
  };

  const selectReportById = (id: string) => {
    const saved = reports.find((r) => r.id === id);
    const tpl = STARTER_REPORT_TEMPLATES.find((t) => t.id === id);
    const chosen = saved ?? tpl;
    if (!chosen) return;
    const cloned = cloneReport(chosen, {
      id: saved ? saved.id : makeId('draft'),
      canEdit: saved ? saved.canEdit ?? true : true,
    });
    setActiveReport(cloned);
    setActivePageId(cloned.pages[0]?.id ?? '');
    setSelectedWidgetId(cloned.pages[0]?.widgets[0]?.id ?? null);
    setCrossFilter(null);
    setDirty(false);
  };

  const startFromTemplate = (tpl: CustomReportDefinition) => {
    const fresh = cloneReport(tpl, {
      id: makeId('draft'),
      name: tpl.id === 'tpl-blank' ? 'Untitled Report' : `${tpl.name}`,
      visibility: 'Personal',
      canEdit: true,
    });
    setActiveReport(fresh);
    setActivePageId(fresh.pages[0]?.id ?? '');
    setSelectedWidgetId(fresh.pages[0]?.widgets[0]?.id ?? null);
    setCrossFilter(null);
    setNewMenuOpen(false);
    setDirty(true);
    if (canPersist) setEditMode(true);
  };

  const isExistingSaved = useMemo(
    () =>
      !activeReport.id.startsWith('draft-') &&
      !activeReport.id.startsWith('tpl-') &&
      reports.some((r) => r.id === activeReport.id),
    [activeReport.id, reports]
  );

  const handleSave = async (asCopy = false) => {
    if (!canPersist) return;
    const trimmedName = activeReport.name.trim() || 'Untitled Report';
    const payload = {
      name: trimmedName,
      description: activeReport.description.trim(),
      visibility: activeReport.visibility,
      pagesJson: JSON.stringify(activeReport.pages),
    };

    setSaving(true);
    try {
      if (isExistingSaved && !asCopy && activeReport.canEdit !== false) {
        const updated = await apiJson<ApiCustomReportDto>(`/custom-reports/${encodeURIComponent(activeReport.id)}`, role, {
          method: 'PUT',
          body: payload,
        });
        const mapped = fromApiDto(updated);
        setReports((prev) => prev.map((r) => (r.id === mapped.id ? mapped : r)));
        setActiveReport(cloneReport(mapped));
        setDirty(false);
        showToast(`Saved report "${mapped.name}"`);
      } else {
        const created = await apiJson<ApiCustomReportDto>('/custom-reports', role, {
          method: 'POST',
          body: asCopy ? { ...payload, name: `${trimmedName} (Copy)` } : payload,
        });
        const mapped = fromApiDto(created);
        setReports((prev) => [mapped, ...prev]);
        setActiveReport(cloneReport(mapped));
        setActivePageId(mapped.pages[0]?.id ?? activePageId);
        setDirty(false);
        setUsingLocalOnly(false);
        showToast(`Saved report "${mapped.name}"`);
      }
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Could not save report to server.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleDeleteReport = async () => {
    if (!isExistingSaved || !canEditCurrent) return;
    if (!(await confirmDialog({ title: 'Delete saved report?', message: `"${activeReport.name}" will be deleted. This can't be undone.`, confirmLabel: 'Delete report', danger: true }))) return;
    setSaving(true);
    try {
      await apiJson<void>(`/custom-reports/${encodeURIComponent(activeReport.id)}`, role, {
        method: 'DELETE',
      });
      const remaining = reports.filter((r) => r.id !== activeReport.id);
      setReports(remaining);
      const fallback = remaining[0] ?? STARTER_REPORT_TEMPLATES[0];
      const next = cloneReport(fallback, {
        id: remaining[0] ? remaining[0].id : makeId('draft'),
        canEdit: remaining[0]?.canEdit ?? true,
      });
      setActiveReport(next);
      setActivePageId(next.pages[0]?.id ?? '');
      setSelectedWidgetId(next.pages[0]?.widgets[0]?.id ?? null);
      setDirty(false);
      showToast(`Deleted report "${activeReport.name}"`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to delete report.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleAddPage = () => {
    const page: ReportPageConfig = {
      id: makeId('pg'),
      title: `Page ${activeReport.pages.length + 1}`,
      widgets: [],
    };
    updateReport((prev) => ({ ...prev, pages: [...prev.pages, page] }));
    setActivePageId(page.id);
    setSelectedWidgetId(null);
    setCrossFilter(null);
  };

  const handleDuplicatePage = (pageId: string) => {
    const idx = activeReport.pages.findIndex((p) => p.id === pageId);
    if (idx < 0) return;
    const orig = activeReport.pages[idx];
    const copy: ReportPageConfig = {
      id: makeId('pg'),
      title: `${orig.title} (Copy)`,
      description: orig.description,
      widgets: orig.widgets.map((w) => ({
        ...w,
        id: makeId('w'),
        filters: w.filters ? w.filters.map((f) => ({ ...f })) : undefined,
      })),
    };
    updateReport((prev) => {
      const next = [...prev.pages];
      next.splice(idx + 1, 0, copy);
      return { ...prev, pages: next };
    });
    setActivePageId(copy.id);
  };

  const handleMovePage = (pageId: string, dir: -1 | 1) => {
    updateReport((prev) => {
      const idx = prev.pages.findIndex((p) => p.id === pageId);
      const target = idx + dir;
      if (idx < 0 || target < 0 || target >= prev.pages.length) return prev;
      const next = [...prev.pages];
      const [item] = next.splice(idx, 1);
      next.splice(target, 0, item);
      return { ...prev, pages: next };
    });
  };

  const handleDeletePage = (pageId: string) => {
    if (activeReport.pages.length <= 1) return;
    const nextPages = activeReport.pages.filter((p) => p.id !== pageId);
    updateReport((prev) => ({ ...prev, pages: nextPages }));
    if (activePageId === pageId) {
      setActivePageId(nextPages[0].id);
      setSelectedWidgetId(nextPages[0].widgets[0]?.id ?? null);
    }
  };

  const exportActivePageCsv = () => {
    if (!activePage || activePage.widgets.length === 0) return;
    const lines: string[] = ['Widget,Category,Value'];
    for (const w of activePage.widgets) {
      if (w.visualType === 'topology') continue;
      const res = runVisualQuery(w, bundle, slicers, crossFilter);
      if (res.points.length === 0) {
        lines.push(`${escapeCsvCell(w.title)},Total,${res.scalarValue}`);
      } else {
        for (const p of res.points) {
          lines.push(`${escapeCsvCell(w.title)},${escapeCsvCell(p.label)},${p.value}`);
        }
      }
    }
    const blob = new Blob([lines.join('\n')], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${activeReport.name.toLowerCase().replace(/[^a-z0-9]+/g, '-')}-${activePage.title.toLowerCase().replace(/[^a-z0-9]+/g, '-')}.csv`;
    a.click();
    URL.revokeObjectURL(url);
    showToast(`Exported "${activePage.title}" data to CSV`);
  };

  const sharedReports = reports.filter((r) => r.visibility === 'Shared');
  const personalReports = reports.filter((r) => r.visibility === 'Personal');
  const activeDataset = selectedWidget
    ? DATASET_CATALOG.find((d) => d.key === selectedWidget.dataset) ?? DATASET_CATALOG[0]
    : DATASET_CATALOG[0];
  const activeDimensions = activeDataset.fields.filter((f) => f.kind === 'dimension');
  const activeMeasures = activeDataset.fields.filter((f) => f.kind === 'measure');
  const activeFilter: WidgetFilter | undefined = selectedWidget?.filters?.[0];

  const updateSelectedFilter = (patch: Partial<WidgetFilter> | null) => {
    if (!selectedWidget) return;
    if (!patch) {
      updateWidget(selectedWidget.id, { filters: [] });
      return;
    }
    const base: WidgetFilter = activeFilter ?? {
      field: activeDimensions[0]?.key ?? 'platform',
      op: 'eq',
      value: '',
    };
    updateWidget(selectedWidget.id, { filters: [{ ...base, ...patch }] });
  };

  return (
    <div className="report-designer-shell" aria-label="Report Designer">
      <div className="card report-designer-toolbar">
        <div className="report-designer-toolbar-row">
          <div className="report-designer-picker">
            <Combobox
              className="select"
              aria-label="Select report"
              value={isExistingSaved ? activeReport.id : ''}
              onChange={(e) => {
                if (e.target.value) selectReportById(e.target.value);
              }}
            >
              {!isExistingSaved && <option value="">Draft: {activeReport.name}</option>}
              {sharedReports.length > 0 && (
                <optgroup label="Shared Reports">
                  {sharedReports.map((r) => (
                    <option key={r.id} value={r.id}>{r.name}</option>
                  ))}
                </optgroup>
              )}
              {personalReports.length > 0 && (
                <optgroup label="Personal Reports">
                  {personalReports.map((r) => (
                    <option key={r.id} value={r.id}>{r.name}</option>
                  ))}
                </optgroup>
              )}
              <optgroup label="Starter Templates">
                {STARTER_REPORT_TEMPLATES.map((t) => (
                  <option key={t.id} value={t.id}>Template: {t.name}</option>
                ))}
              </optgroup>
            </Combobox>

            <div className="report-designer-new-wrap">
              <button
                type="button"
                className="btn btn-sm"
                onClick={() => setNewMenuOpen((o) => !o)}
              >
                <Plus size={14} aria-hidden="true" /> New Report
              </button>
              {newMenuOpen && (
                <div className="report-designer-menu" role="menu">
                  {STARTER_REPORT_TEMPLATES.map((tpl) => (
                    <button
                      key={tpl.id}
                      type="button"
                      role="menuitem"
                      className="report-designer-menu-item"
                      onClick={() => startFromTemplate(tpl)}
                    >
                      <strong>{tpl.name}</strong>
                      <span>{tpl.description}</span>
                    </button>
                  ))}
                </div>
              )}
            </div>
          </div>

          <div className="report-designer-actions">
            {canPersist && (
              <button
                type="button"
                className="btn btn-sm"
                onClick={() => setEditMode((m) => !m)}
              >
                {editMode ? (
                  <>
                    <Eye size={14} aria-hidden="true" /> Preview
                  </>
                ) : (
                  <>
                    <Edit3 size={14} aria-hidden="true" /> Edit
                  </>
                )}
              </button>
            )}
            <button
              type="button"
              className="btn btn-sm"
              disabled={!activePage || activePage.widgets.length === 0}
              onClick={exportActivePageCsv}
            >
              <Download size={14} aria-hidden="true" /> Export CSV
            </button>
            {canPersist && isExistingSaved && (
              <button
                type="button"
                className="btn btn-sm"
                disabled={saving}
                onClick={() => void handleSave(true)}
              >
                <Copy size={14} aria-hidden="true" /> Save Copy
              </button>
            )}
            {canEditCurrent && (
              <button
                type="button"
                className="btn btn-sm btn-primary"
                disabled={saving}
                onClick={() => void handleSave(false)}
              >
                <Save size={14} aria-hidden="true" /> {saving ? 'Saving…' : dirty ? 'Save*' : 'Save'}
              </button>
            )}
            {canEditCurrent && isExistingSaved && (
              <button
                type="button"
                className="btn btn-sm btn-danger"
                disabled={saving}
                aria-label="Delete report"
                onClick={() => void handleDeleteReport()}
              >
                <Trash2 size={14} aria-hidden="true" />
              </button>
            )}
          </div>
        </div>

        {editMode && canEditCurrent && (
          <div className="report-designer-meta-row">
            <input
              className="input"
              aria-label="Report Name"
              placeholder="Report name"
              value={activeReport.name}
              onChange={(e) => updateReport((prev) => ({ ...prev, name: e.target.value }))}
            />
            <input
              className="input"
              aria-label="Report Description"
              placeholder="Short description (optional)"
              value={activeReport.description}
              onChange={(e) => updateReport((prev) => ({ ...prev, description: e.target.value }))}
            />
            <Combobox
              className="select"
              aria-label="Report Visibility"
              value={activeReport.visibility}
              onChange={(e) =>
                updateReport((prev) => ({
                  ...prev,
                  visibility: e.target.value === 'Personal' ? 'Personal' : 'Shared',
                }))
              }
            >
              <option value="Shared">Shared</option>
              <option value="Personal">Personal</option>
            </Combobox>
          </div>
        )}

        <div className="report-designer-slicers" aria-label="Report slicers">
          <span className="report-slicer-label">
            <Filter size={13} aria-hidden="true" /> Slicers:
          </span>
          <Combobox
            className="select report-slicer-select"
            aria-label="Filter by Platform"
            value={slicers.platform ?? 'All'}
            onChange={(e) => setSlicers((s) => ({ ...s, platform: e.target.value }))}
          >
            <option value="All">Platform: All</option>
            <option value="Snow Atlas">Snow Atlas</option>
            <option value="SLM">SLM</option>
            <option value="SPE">SPE</option>
            <option value="Flexera One">Flexera One</option>
            <option value="Xensam">Xensam</option>
            <option value="Dex">Dex</option>
            <option value="Zluri">Zluri</option>
          </Combobox>
          <Combobox
            className="select report-slicer-select"
            aria-label="Filter by Managed Service"
            value={slicers.managed ?? 'all'}
            onChange={(e) =>
              setSlicers((s) => ({ ...s, managed: e.target.value as GlobalSlicers['managed'] }))
            }
          >
            <option value="all">Managed: All</option>
            <option value="yes">Managed only</option>
            <option value="no">Unmanaged only</option>
          </Combobox>
          <label className="report-slicer-check">
            <input
              type="checkbox"
              checked={Boolean(slicers.hotOnly)}
              onChange={(e) => setSlicers((s) => ({ ...s, hotOnly: e.target.checked }))}
            />
            HOT customers only
          </label>
          {crossFilter && (
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => setCrossFilter(null)}
            >
              Cross-filter: {crossFilter.label} <X size={12} aria-hidden="true" />
            </button>
          )}
          {usingLocalOnly && (
            <span className="report-meta" style={{ marginLeft: 'auto' }}>
              Local preview mode
            </span>
          )}
        </div>
      </div>

      <div className={`report-designer-workspace ${editMode && canEditCurrent ? 'with-inspector' : ''}`}>
        <div className="report-designer-canvas">
          {activePage && activePage.widgets.length === 0 ? (
            <div className="card report-designer-empty">
              <h3>{activePage.title} is empty</h3>
              <p>Pick a chart, KPI, gauge, diagram or summary table from the Visualizations panel to start building this page.</p>
              {canEditCurrent && (
                <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', justifyContent: 'center' }}>
                  <button type="button" className="btn btn-primary btn-sm" onClick={() => addWidget('bar')}>
                    <Plus size={14} aria-hidden="true" /> Add Bar Chart
                  </button>
                  <button type="button" className="btn btn-sm" onClick={() => addWidget('donut')}>
                    Add Donut Chart
                  </button>
                  <button type="button" className="btn btn-sm" onClick={() => addWidget('topology')}>
                    Add Estate Topology
                  </button>
                </div>
              )}
            </div>
          ) : (
            activePage && (
              <DashboardWidgetGrid
                widgets={activePage.widgets}
                bundle={bundle}
                slicers={slicers}
                designMode={editMode && canEditCurrent}
                selectedId={selectedWidgetId}
                onSelect={setSelectedWidgetId}
                onResize={(id, span: WidgetSpan) => updateWidget(id, { span })}
                onMove={moveWidget}
                onDuplicate={duplicateWidget}
                onDelete={deleteWidget}
                crossFilter={crossFilter}
                onCrossFilterChange={setCrossFilter}
              />
            )
          )}
        </div>

        {editMode && canEditCurrent && (
          <aside className="card report-designer-inspector" aria-label="Visualizations and fields inspector">
            <div className="inspector-section">
              <div className="inspector-section-head">
                <h3>Visualizations</h3>
                <button
                  type="button"
                  className="btn btn-sm"
                  onClick={() => addWidget(selectedWidget?.visualType ?? 'bar')}
                >
                  <Plus size={13} aria-hidden="true" /> Add Visual
                </button>
              </div>
              <div className="inspector-visual-grid">
                {VISUAL_TYPE_META.map((vt) => {
                  const isActive = selectedWidget?.visualType === vt.key;
                  return (
                    <button
                      key={vt.key}
                      type="button"
                      className={`inspector-visual-btn ${isActive ? 'active' : ''}`}
                      title={vt.description}
                      onClick={() => {
                        if (selectedWidget) {
                          updateWidget(selectedWidget.id, {
                            visualType: vt.key,
                            span: vt.key === 'topology' ? 12 : selectedWidget.span,
                            targetValue: vt.key === 'gauge' ? selectedWidget.targetValue ?? 100 : selectedWidget.targetValue,
                          });
                        } else {
                          addWidget(vt.key);
                        }
                      }}
                    >
                      {vt.shortLabel}
                    </button>
                  );
                })}
              </div>
            </div>

            <div className="inspector-section">
              <h3>Data &amp; Fields</h3>
              {!selectedWidget ? (
                <p className="report-meta">Select a visual on the canvas, or click a chart type above to add one.</p>
              ) : (
                <div className="inspector-fields">
                  <div className="field">
                    <label>Title</label>
                    <input
                      className="input"
                      aria-label="Visual Title"
                      value={selectedWidget.title}
                      onChange={(e) => updateWidget(selectedWidget.id, { title: e.target.value })}
                    />
                  </div>
                  <div className="field">
                    <label>Subtitle</label>
                    <input
                      className="input"
                      aria-label="Visual Subtitle"
                      placeholder="Optional caption"
                      value={selectedWidget.subtitle ?? ''}
                      onChange={(e) =>
                        updateWidget(selectedWidget.id, { subtitle: e.target.value || undefined })
                      }
                    />
                  </div>
                  <div className="field">
                    <label>Dataset</label>
                    <Combobox
                      className="select"
                      aria-label="Visual Dataset"
                      value={selectedWidget.dataset}
                      onChange={(e) => {
                        const nextKey = e.target.value as DatasetKey;
                        const meta = DATASET_CATALOG.find((d) => d.key === nextKey) ?? DATASET_CATALOG[0];
                        updateWidget(selectedWidget.id, {
                          dataset: nextKey,
                          groupBy: meta.fields.find((f) => f.kind === 'dimension')?.key,
                          seriesBy: undefined,
                          valueField: meta.fields.find((f) => f.kind === 'measure')?.key,
                          filters: [],
                        });
                      }}
                    >
                      {DATASET_CATALOG.map((ds) => (
                        <option key={ds.key} value={ds.key}>{ds.label}</option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="field">
                    <label>Group By</label>
                    <Combobox
                      className="select"
                      aria-label="Visual Group By"
                      value={selectedWidget.groupBy ?? ''}
                      onChange={(e) =>
                        updateWidget(selectedWidget.id, { groupBy: e.target.value || undefined })
                      }
                    >
                      <option value="">(None / total)</option>
                      {activeDimensions.map((dim) => (
                        <option key={dim.key} value={dim.key}>{dim.label}</option>
                      ))}
                    </Combobox>
                  </div>
                  {selectedWidget.visualType === 'stacked-bar' && (
                    <div className="field">
                      <label>Series By</label>
                      <Combobox
                        className="select"
                        aria-label="Visual Series By"
                        value={selectedWidget.seriesBy ?? ''}
                        onChange={(e) =>
                          updateWidget(selectedWidget.id, { seriesBy: e.target.value || undefined })
                        }
                      >
                        <option value="">(None)</option>
                        {activeDimensions.map((dim) => (
                          <option key={dim.key} value={dim.key}>{dim.label}</option>
                        ))}
                      </Combobox>
                    </div>
                  )}
                  <div className="field">
                    <label>Aggregation</label>
                    <Combobox
                      className="select"
                      aria-label="Visual Aggregation"
                      value={selectedWidget.aggregation}
                      onChange={(e) =>
                        updateWidget(selectedWidget.id, { aggregation: e.target.value as Aggregation })
                      }
                    >
                      <option value="count">Count</option>
                      <option value="sum">Sum</option>
                      <option value="avg">Average</option>
                      <option value="min">Minimum</option>
                      <option value="max">Maximum</option>
                    </Combobox>
                  </div>
                  {activeMeasures.length > 0 && selectedWidget.aggregation !== 'count' && (
                    <div className="field">
                      <label>Value Field</label>
                      <Combobox
                        className="select"
                        aria-label="Visual Value Field"
                        value={selectedWidget.valueField ?? activeMeasures[0].key}
                        onChange={(e) =>
                          updateWidget(selectedWidget.id, { valueField: e.target.value || undefined })
                        }
                      >
                        {activeMeasures.map((m) => (
                          <option key={m.key} value={m.key}>{m.label}</option>
                        ))}
                      </Combobox>
                    </div>
                  )}
                  <div className="inspector-row-2">
                    <div className="field">
                      <label>Sort</label>
                      <Combobox
                        className="select"
                        aria-label="Visual Sort"
                        value={selectedWidget.sortBy ?? 'value-desc'}
                        onChange={(e) =>
                          updateWidget(selectedWidget.id, {
                            sortBy: e.target.value as VisualWidgetConfig['sortBy'],
                          })
                        }
                      >
                        <option value="value-desc">Desc</option>
                        <option value="value-asc">Asc</option>
                        <option value="label-asc">A–Z</option>
                      </Combobox>
                    </div>
                    <div className="field">
                      <label>Top N</label>
                      <input
                        className="input"
                        type="number"
                        min={1}
                        max={50}
                        placeholder="All"
                        aria-label="Visual Top N"
                        value={selectedWidget.topN ?? ''}
                        onChange={(e) =>
                          updateWidget(selectedWidget.id, {
                            topN: e.target.value ? Math.max(1, Math.min(50, Number(e.target.value))) : undefined,
                          })
                        }
                      />
                    </div>
                  </div>
                  <div className="field">
                    <label>Colour Palette</label>
                    <Combobox
                      className="select"
                      aria-label="Visual Palette"
                      value={selectedWidget.palette ?? 'brand'}
                      onChange={(e) =>
                        updateWidget(selectedWidget.id, { palette: e.target.value as ColorPalette })
                      }
                    >
                      <option value="brand">Brand (Purple / Magenta)</option>
                      <option value="rag">RAG (Green / Amber / Red)</option>
                      <option value="cool">Cool (Blue / Teal)</option>
                      <option value="warm">Warm (Red / Amber)</option>
                      <option value="vivid">Vivid</option>
                    </Combobox>
                  </div>
                  {selectedWidget.visualType === 'gauge' && (
                    <div className="field">
                      <label>Target</label>
                      <input
                        className="input"
                        type="number"
                        min={1}
                        aria-label="Gauge Target"
                        value={selectedWidget.targetValue ?? 100}
                        onChange={(e) =>
                          updateWidget(selectedWidget.id, {
                            targetValue: e.target.value ? Number(e.target.value) : 100,
                          })
                        }
                      />
                    </div>
                  )}
                  <div className="field">
                    <label>Filter Field</label>
                    <Combobox
                      className="select"
                      aria-label="Visual Filter Field"
                      value={activeFilter?.field ?? ''}
                      onChange={(e) =>
                        e.target.value
                          ? updateSelectedFilter({ field: e.target.value })
                          : updateSelectedFilter(null)
                      }
                    >
                      <option value="">(None)</option>
                      {activeDimensions.map((dim) => (
                        <option key={dim.key} value={dim.key}>{dim.label}</option>
                      ))}
                    </Combobox>
                  </div>
                  {activeFilter?.field && (
                    <div className="inspector-row-2">
                      <div className="field">
                        <label>Op</label>
                        <Combobox
                          className="select"
                          aria-label="Visual Filter Operator"
                          value={activeFilter.op}
                          onChange={(e) =>
                            updateSelectedFilter({ op: e.target.value as WidgetFilter['op'] })
                          }
                        >
                          <option value="eq">Equals</option>
                          <option value="neq">Not eq</option>
                          <option value="contains">Contains</option>
                        </Combobox>
                      </div>
                      <div className="field">
                        <label>Value</label>
                        <input
                          className="input"
                          aria-label="Visual Filter Value"
                          value={activeFilter.value}
                          placeholder="e.g. Open"
                          onChange={(e) => updateSelectedFilter({ value: e.target.value })}
                        />
                      </div>
                    </div>
                  )}
                  <div className="inspector-checks">
                    <label>
                      <input
                        type="checkbox"
                        checked={selectedWidget.showLegend !== false}
                        onChange={(e) => updateWidget(selectedWidget.id, { showLegend: e.target.checked })}
                      />
                      Legend
                    </label>
                    <label>
                      <input
                        type="checkbox"
                        checked={selectedWidget.showValues !== false}
                        onChange={(e) => updateWidget(selectedWidget.id, { showValues: e.target.checked })}
                      />
                      Values
                    </label>
                  </div>
                </div>
              )}
            </div>
          </aside>
        )}
      </div>

      <div className="card report-designer-pages" role="tablist" aria-label="Report pages">
        {activeReport.pages.map((pg, idx) => {
          const isCurrent = pg.id === activePage?.id;
          return (
            <div key={pg.id} className={`report-page-tab ${isCurrent ? 'active' : ''}`}>
              {renamingPageId === pg.id && canEditCurrent ? (
                <input
                  className="report-page-rename"
                  autoFocus
                  aria-label="Rename page"
                  value={pg.title}
                  onChange={(e) =>
                    updateReport((prev) => ({
                      ...prev,
                      pages: prev.pages.map((p) => (p.id === pg.id ? { ...p, title: e.target.value } : p)),
                    }))
                  }
                  onBlur={() => setRenamingPageId(null)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter' || e.key === 'Escape') setRenamingPageId(null);
                  }}
                />
              ) : (
                <button
                  type="button"
                  role="tab"
                  aria-selected={isCurrent}
                  className="report-page-tab-btn"
                  onClick={() => {
                    setActivePageId(pg.id);
                    setSelectedWidgetId(pg.widgets[0]?.id ?? null);
                    setCrossFilter(null);
                  }}
                  onDoubleClick={() => {
                    if (editMode && canEditCurrent) setRenamingPageId(pg.id);
                  }}
                  title={editMode && canEditCurrent ? 'Double-click to rename' : pg.title}
                >
                  {pg.title}
                </button>
              )}
              {isCurrent && editMode && canEditCurrent && (
                <span className="report-page-tab-tools">
                  <button
                    type="button"
                    className="btn-icon-tiny"
                    disabled={idx === 0}
                    aria-label="Move page left"
                    onClick={() => handleMovePage(pg.id, -1)}
                  >
                    <ArrowLeft size={11} aria-hidden="true" />
                  </button>
                  <button
                    type="button"
                    className="btn-icon-tiny"
                    disabled={idx === activeReport.pages.length - 1}
                    aria-label="Move page right"
                    onClick={() => handleMovePage(pg.id, 1)}
                  >
                    <ArrowRight size={11} aria-hidden="true" />
                  </button>
                  <button
                    type="button"
                    className="btn-icon-tiny"
                    aria-label="Duplicate page"
                    onClick={() => handleDuplicatePage(pg.id)}
                  >
                    <Copy size={11} aria-hidden="true" />
                  </button>
                  {activeReport.pages.length > 1 && (
                    <button
                      type="button"
                      className="btn-icon-tiny"
                      aria-label={`Delete page ${pg.title}`}
                      onClick={() => handleDeletePage(pg.id)}
                    >
                      <X size={11} aria-hidden="true" />
                    </button>
                  )}
                </span>
              )}
            </div>
          );
        })}
        {canEditCurrent && (
          <button type="button" className="btn btn-sm" onClick={handleAddPage}>
            <Plus size={13} aria-hidden="true" /> Add Page
          </button>
        )}
      </div>
    </div>
  );
};
