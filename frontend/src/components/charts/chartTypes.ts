export type VisualType =
  | 'kpi'
  | 'bar'
  | 'horizontal-bar'
  | 'stacked-bar'
  | 'donut'
  | 'line'
  | 'area'
  | 'gauge'
  | 'topology'
  | 'table';

export type DatasetKey =
  | 'accounts'
  | 'cases'
  | 'renewals'
  | 'projects'
  | 'tasks'
  | 'servers'
  | 'estate';

export type Aggregation = 'count' | 'sum' | 'avg' | 'min' | 'max';

export type ColorPalette = 'brand' | 'rag' | 'cool' | 'warm' | 'vivid';

export type WidgetSpan = 4 | 6 | 8 | 12;

export interface WidgetFilter {
  field: string;
  op: 'eq' | 'neq' | 'contains';
  value: string;
}

export interface VisualWidgetConfig {
  id: string;
  title: string;
  subtitle?: string;
  visualType: VisualType;
  dataset: DatasetKey;
  groupBy?: string;
  seriesBy?: string;
  valueField?: string;
  aggregation: Aggregation;
  sortBy?: 'value-desc' | 'value-asc' | 'label-asc';
  topN?: number;
  span: WidgetSpan;
  palette?: ColorPalette;
  filters?: WidgetFilter[];
  showLegend?: boolean;
  showValues?: boolean;
  targetValue?: number;
  notes?: string;
}

export interface PageLayoutConfig {
  version: 1;
  columns?: 1 | 2 | 3;
  density?: 'standard' | 'compact';
  placement?: 'top' | 'bottom';
  hiddenSections?: string[];
  sectionOrder?: string[];
  widgets: VisualWidgetConfig[];
}

export interface ReportSlicerConfig {
  field: string;
  dataset: DatasetKey;
  label: string;
}

export interface ReportPageConfig {
  id: string;
  title: string;
  description?: string;
  slicers?: ReportSlicerConfig[];
  widgets: VisualWidgetConfig[];
}

export interface CustomReportDefinition {
  id: string;
  name: string;
  description: string;
  visibility: 'Shared' | 'Personal';
  pages: ReportPageConfig[];
  createdByUserId?: string | null;
  createdByName?: string;
  updatedByName?: string;
  createdAt?: string;
  updatedAt?: string;
  canEdit?: boolean;
}

export interface CrossFilterState {
  dataset: DatasetKey;
  field: string;
  value: string;
  label: string;
  accountIds?: Set<string>;
}

export const VISUAL_TYPE_META: ReadonlyArray<{
  key: VisualType;
  label: string;
  shortLabel: string;
  description: string;
}> = [
  { key: 'kpi', label: 'KPI Card', shortLabel: 'KPI', description: 'Single headline metric' },
  { key: 'bar', label: 'Bar Chart', shortLabel: 'Bar', description: 'Compare values vertically' },
  { key: 'horizontal-bar', label: 'Horizontal Bar', shortLabel: 'H-Bar', description: 'Ranked horizontal bars' },
  { key: 'stacked-bar', label: 'Stacked Bar', shortLabel: 'Stacked', description: 'Compare series breakdowns' },
  { key: 'donut', label: 'Donut Chart', shortLabel: 'Donut', description: 'Part-to-whole share ring' },
  { key: 'line', label: 'Line Chart', shortLabel: 'Line', description: 'Trend across categories' },
  { key: 'area', label: 'Area Chart', shortLabel: 'Area', description: 'Filled trend silhouette' },
  { key: 'gauge', label: 'RAG Gauge', shortLabel: 'Gauge', description: 'Progress vs target (0–100%)' },
  { key: 'topology', label: 'Estate Topology', shortLabel: 'Diagram', description: 'Cloud, SPE & Dedicated map' },
  { key: 'table', label: 'Summary Table', shortLabel: 'Table', description: 'Grouped numeric breakdown' },
];

export const PALETTES: Record<ColorPalette, string[]> = {
  brand: ['#6628d9', '#b8218e', '#0ea5e9', '#16a34a', '#d97706', '#6366f1', '#14b8a6', '#64748b'],
  rag: ['#16a34a', '#d97706', '#dc2626', '#64748b', '#0ea5e9', '#6628d9'],
  cool: ['#0284c7', '#4f46e5', '#0d9488', '#6366f1', '#06b6d4', '#7c3aed', '#64748b'],
  warm: ['#dc2626', '#ea580c', '#d97706', '#b8218e', '#ca8a04', '#9333ea', '#78716c'],
  vivid: ['#7c3aed', '#ec4899', '#10b981', '#3b82f6', '#f59e0b', '#ef4444', '#06b6d4', '#84cc16'],
};

const RAG_COLOR_MAP: Record<string, string> = {
  green: '#16a34a',
  healthy: '#16a34a',
  ok: '#16a34a',
  running: '#16a34a',
  active: '#16a34a',
  live: '#16a34a',
  completed: '#16a34a',
  amber: '#d97706',
  warning: '#d97706',
  stale: '#d97706',
  medium: '#d97706',
  moderate: '#d97706',
  'in progress': '#d97706',
  red: '#dc2626',
  critical: '#dc2626',
  high: '#dc2626',
  '1 - critical': '#dc2626',
  '2 - high': '#ea580c',
  '3 - moderate': '#d97706',
  '4 - low': '#16a34a',
  stopped: '#dc2626',
  offline: '#dc2626',
  expired: '#dc2626',
  error: '#dc2626',
  'attention': '#d97706',
};

export function pickSeriesColor(label: string, index: number, palette: ColorPalette = 'brand'): string {
  if (palette === 'rag') {
    const key = label.trim().toLowerCase();
    for (const [k, color] of Object.entries(RAG_COLOR_MAP)) {
      if (key === k || key.includes(k)) return color;
    }
  }
  const list = PALETTES[palette] ?? PALETTES.brand;
  return list[index % list.length];
}

export function formatMetricValue(value: number, suffix = ''): string {
  if (!Number.isFinite(value)) return '0';
  const rounded = Number.isInteger(value) ? value : Math.round(value * 10) / 10;
  return `${rounded.toLocaleString('en-GB')}${suffix}`;
}
