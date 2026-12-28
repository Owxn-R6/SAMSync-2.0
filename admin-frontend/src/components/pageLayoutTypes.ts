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

export const EMPTY_LAYOUT: PageLayoutConfig = {
  version: 1,
  columns: 3,
  density: 'standard',
  placement: 'top',
  hiddenSections: [],
  sectionOrder: [],
  widgets: [],
};

export const VISUAL_TYPES: ReadonlyArray<{ key: VisualType; label: string }> = [
  { key: 'kpi', label: 'KPI Card' },
  { key: 'bar', label: 'Bar Chart' },
  { key: 'horizontal-bar', label: 'Horizontal Bar' },
  { key: 'stacked-bar', label: 'Stacked Bar' },
  { key: 'donut', label: 'Donut Chart' },
  { key: 'line', label: 'Line Chart' },
  { key: 'area', label: 'Area Chart' },
  { key: 'gauge', label: 'RAG Gauge' },
  { key: 'topology', label: 'Estate Topology' },
  { key: 'table', label: 'Summary Table' },
];

export const DATASET_OPTIONS: ReadonlyArray<{
  key: DatasetKey;
  label: string;
  dimensions: ReadonlyArray<{ key: string; label: string }>;
  measures: ReadonlyArray<{ key: string; label: string }>;
}> = [
  {
    key: 'accounts',
    label: 'Customers',
    dimensions: [
      { key: 'platform', label: 'Platform' },
      { key: 'platformLocation', label: 'Location / SPE' },
      { key: 'managedTier', label: 'Managed Tier' },
      { key: 'hotStatus', label: 'HOT Status' },
      { key: 'supportOwner', label: 'Support Owner' },
    ],
    measures: [{ key: 'deviceCount', label: 'Device Count' }],
  },
  {
    key: 'cases',
    label: 'Support Cases',
    dimensions: [
      { key: 'priority', label: 'Priority' },
      { key: 'state', label: 'State' },
      { key: 'source', label: 'Source' },
      { key: 'statusBucket', label: 'Open / Closed' },
      { key: 'openedMonth', label: 'Opened Month' },
    ],
    measures: [],
  },
  {
    key: 'renewals',
    label: 'Renewals',
    dimensions: [
      { key: 'statusBucket', label: 'Renewal Bucket' },
      { key: 'platform', label: 'Platform' },
      { key: 'billingSchedule', label: 'Billing Schedule' },
      { key: 'dealLength', label: 'Deal Length' },
    ],
    measures: [
      { key: 'licenseCount', label: 'Licence Count' },
      { key: 'daysUntil', label: 'Days Until Renewal' },
    ],
  },
  {
    key: 'projects',
    label: 'Consultancy Projects',
    dimensions: [
      { key: 'status', label: 'Status' },
      { key: 'projectType', label: 'Project Type' },
      { key: 'owner', label: 'Owner' },
    ],
    measures: [{ key: 'progressPercent', label: 'Progress %' }],
  },
  {
    key: 'tasks',
    label: 'Consultancy Tasks',
    dimensions: [
      { key: 'status', label: 'Status' },
      { key: 'priority', label: 'Priority' },
      { key: 'assignee', label: 'Assignee' },
    ],
    measures: [{ key: 'effortHours', label: 'Effort Hours' }],
  },
  {
    key: 'servers',
    label: 'Hosted Servers',
    dimensions: [
      { key: 'monitorRag', label: 'Health RAG' },
      { key: 'hostingType', label: 'Hosting Type' },
      { key: 'speEnvironment', label: 'SPE Environment' },
      { key: 'purpose', label: 'Server Role' },
    ],
    measures: [
      { key: 'cpuUsagePercent', label: 'CPU %' },
      { key: 'ramGb', label: 'Total RAM (GB)' },
    ],
  },
  {
    key: 'estate',
    label: 'Estate Health (SLM & Atlas)',
    dimensions: [
      { key: 'platformGroup', label: 'Platform Group' },
      { key: 'hostingBucket', label: 'Hosting / Environment' },
      { key: 'orbitRag', label: 'ORBIT Health RAG' },
      { key: 'attentionStatus', label: 'Attention Status' },
    ],
    measures: [
      { key: 'activeDevices', label: 'Active Devices' },
      { key: 'reportingDevices', label: 'Reporting Devices' },
      { key: 'unseen90Days', label: '90+ Days Unseen' },
    ],
  },
];

export const ROUTE_SECTIONS: Record<string, ReadonlyArray<{ key: string; label: string }>> = {
  '/': [{ key: 'visuals', label: 'Default Visual Overview diagrams' }],
  '/estate-health': [{ key: 'visuals', label: 'Default Estate Topology & RAG diagrams' }],
  '/reporting': [{ key: 'visuals', label: 'Default Renewal summary diagrams' }],
};

export const WIDGET_PRESETS: ReadonlyArray<{ label: string; widget: Omit<VisualWidgetConfig, 'id'> }> = [
  {
    label: 'Platform Mix Donut',
    widget: {
      title: 'Customers by Platform',
      visualType: 'donut',
      dataset: 'accounts',
      groupBy: 'platform',
      aggregation: 'count',
      span: 4,
      palette: 'brand',
      showLegend: true,
    },
  },
  {
    label: 'Open Cases by Priority',
    widget: {
      title: 'Open Cases by Priority',
      visualType: 'bar',
      dataset: 'cases',
      groupBy: 'priority',
      aggregation: 'count',
      filters: [{ field: 'statusBucket', op: 'eq', value: 'Open' }],
      span: 6,
      palette: 'rag',
      showValues: true,
    },
  },
  {
    label: 'Estate Topology Diagram',
    widget: {
      title: 'Estate Architecture Topology',
      visualType: 'topology',
      dataset: 'estate',
      aggregation: 'count',
      span: 12,
      palette: 'rag',
    },
  },
  {
    label: 'Server Health RAG',
    widget: {
      title: 'Hosted Server Health RAG',
      visualType: 'donut',
      dataset: 'servers',
      groupBy: 'monitorRag',
      aggregation: 'count',
      span: 4,
      palette: 'rag',
      showLegend: true,
    },
  },
  {
    label: 'SLM vs Atlas Devices',
    widget: {
      title: 'Active Devices by Platform Group',
      visualType: 'horizontal-bar',
      dataset: 'estate',
      groupBy: 'platformGroup',
      valueField: 'activeDevices',
      aggregation: 'sum',
      span: 6,
      palette: 'cool',
    },
  },
  {
    label: 'Renewals Horizon',
    widget: {
      title: 'Renewals by Time Horizon',
      visualType: 'bar',
      dataset: 'renewals',
      groupBy: 'statusBucket',
      aggregation: 'count',
      span: 6,
      palette: 'rag',
      showValues: true,
    },
  },
];

export function parseLayoutJson(raw?: string | null): PageLayoutConfig {
  if (!raw || !raw.trim()) return { ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] };
  try {
    const parsed = JSON.parse(raw) as Partial<PageLayoutConfig>;
    if (!parsed || typeof parsed !== 'object') {
      return { ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] };
    }
    return {
      version: 1,
      columns: parsed.columns === 1 || parsed.columns === 2 || parsed.columns === 3 ? parsed.columns : 3,
      density: parsed.density === 'compact' ? 'compact' : 'standard',
      placement: parsed.placement === 'bottom' ? 'bottom' : 'top',
      hiddenSections: Array.isArray(parsed.hiddenSections)
        ? parsed.hiddenSections.filter((x): x is string => typeof x === 'string')
        : [],
      sectionOrder: Array.isArray(parsed.sectionOrder)
        ? parsed.sectionOrder.filter((x): x is string => typeof x === 'string')
        : [],
      widgets: Array.isArray(parsed.widgets) ? parsed.widgets : [],
    };
  } catch {
    return { ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] };
  }
}

export function serializeLayoutJson(layout: PageLayoutConfig): string | null {
  const hasContent =
    layout.widgets.length > 0 ||
    (layout.hiddenSections?.length ?? 0) > 0 ||
    layout.density === 'compact' ||
    layout.placement === 'bottom' ||
    (layout.columns && layout.columns !== 3);
  return hasContent ? JSON.stringify({ ...layout, version: 1 }) : null;
}

export function makeWidgetId(): string {
  return `w-${Math.random().toString(36).slice(2, 9)}`;
}
