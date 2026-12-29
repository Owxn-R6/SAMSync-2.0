import { allPlatforms, isOnSpe } from '../../data/accountFieldOptions';
import { customerPlatforms } from '../../data/productPlatforms';
import type {
  Account,
  AccountRenewal,
  ConsultancyProject,
  ConsultancyTask,
  EstateHealthResponse,
  MasterServer,
  SupportCase,
} from '../../types';
import { formatCheckInAge, isServerAlerting, worstServerStatus } from '../../utils/serverHealth';
import type {
  Aggregation,
  CrossFilterState,
  CustomReportDefinition,
  DatasetKey,
  PageLayoutConfig,
  VisualWidgetConfig,
} from './chartTypes';
import type { DrillRecord } from '../../utils/drill';

export interface DataBundle {
  accounts: Account[];
  cases: SupportCase[];
  renewals: AccountRenewal[];
  projects: ConsultancyProject[];
  tasks: ConsultancyTask[];
  servers: MasterServer[];
  estate?: EstateHealthResponse | null;
}

export interface GlobalSlicers {
  platform?: string;
  managed?: 'all' | 'yes' | 'no';
  hotOnly?: boolean;
}

export interface DatasetFieldDef {
  key: string;
  label: string;
  kind: 'dimension' | 'measure';
}

export interface DatasetCatalogEntry {
  key: DatasetKey;
  label: string;
  description: string;
  fields: DatasetFieldDef[];
}

export const DATASET_CATALOG: DatasetCatalogEntry[] = [
  {
    key: 'accounts',
    label: 'Customers',
    description: 'Platform, hosting, managed tier, HOT status & device counts',
    fields: [
      { key: 'platform', label: 'Platform', kind: 'dimension' },
      { key: 'platformLocation', label: 'Location / SPE', kind: 'dimension' },
      { key: 'customerType', label: 'Customer Type', kind: 'dimension' },
      { key: 'managedTier', label: 'Managed Tier', kind: 'dimension' },
      { key: 'hotStatus', label: 'HOT Status', kind: 'dimension' },
      { key: 'supportOwner', label: 'Support Owner', kind: 'dimension' },
      { key: 'billingSchedule', label: 'Billing Schedule', kind: 'dimension' },
      { key: 'deviceCount', label: 'Device Count', kind: 'measure' },
    ],
  },
  {
    key: 'cases',
    label: 'Cases',
    description: 'Priority, state, source, open/closed & vendor cases',
    fields: [
      { key: 'priority', label: 'Priority', kind: 'dimension' },
      { key: 'state', label: 'State', kind: 'dimension' },
      { key: 'source', label: 'Source', kind: 'dimension' },
      { key: 'assignmentGroup', label: 'Group', kind: 'dimension' },
      { key: 'statusBucket', label: 'Open / Closed', kind: 'dimension' },
      { key: 'accountName', label: 'Customer', kind: 'dimension' },
      { key: 'openedMonth', label: 'Opened Month', kind: 'dimension' },
    ],
  },
  {
    key: 'renewals',
    label: 'Renewals',
    description: 'Renewal status, horizon bucket, deal length & licence counts',
    fields: [
      { key: 'statusBucket', label: 'Renewal Bucket', kind: 'dimension' },
      { key: 'platform', label: 'Platform', kind: 'dimension' },
      { key: 'billingSchedule', label: 'Billing Schedule', kind: 'dimension' },
      { key: 'dealLength', label: 'Deal Length', kind: 'dimension' },
      { key: 'expiredLabel', label: 'Active / Expired', kind: 'dimension' },
      { key: 'licenseCount', label: 'Licence Count', kind: 'measure' },
      { key: 'daysUntil', label: 'Days Until Renewal', kind: 'measure' },
    ],
  },
  {
    key: 'projects',
    label: 'Consultancy Projects',
    description: 'Delivery status, product type & project owners',
    fields: [
      { key: 'status', label: 'Status', kind: 'dimension' },
      { key: 'projectType', label: 'Project Type', kind: 'dimension' },
      { key: 'owner', label: 'Owner', kind: 'dimension' },
      { key: 'accountName', label: 'Customer', kind: 'dimension' },
      { key: 'progressPercent', label: 'Progress %', kind: 'measure' },
    ],
  },
  {
    key: 'tasks',
    label: 'Consultancy Tasks',
    description: 'Task statuses, priority & assignees',
    fields: [
      { key: 'status', label: 'Status', kind: 'dimension' },
      { key: 'priority', label: 'Priority', kind: 'dimension' },
      { key: 'assignee', label: 'Assignee', kind: 'dimension' },
      { key: 'effortHours', label: 'Effort Hours', kind: 'measure' },
    ],
  },
  {
    key: 'servers',
    label: 'Hosted Servers',
    description: 'Dedicated & SPE servers, health RAG, CPU/RAM & check-in state',
    fields: [
      { key: 'monitorRag', label: 'Health RAG', kind: 'dimension' },
      { key: 'hostingType', label: 'Hosting Type', kind: 'dimension' },
      { key: 'speEnvironment', label: 'SPE Environment', kind: 'dimension' },
      { key: 'purpose', label: 'Server Role', kind: 'dimension' },
      { key: 'checkInState', label: 'Heartbeat State', kind: 'dimension' },
      { key: 'owner', label: 'Owner', kind: 'dimension' },
      { key: 'cpuUsagePercent', label: 'CPU %', kind: 'measure' },
      { key: 'ramGb', label: 'Total RAM (GB)', kind: 'measure' },
      { key: 'impactedCount', label: 'Impacted Customers', kind: 'measure' },
    ],
  },
  {
    key: 'estate',
    label: 'Estate Health (SLM & Atlas)',
    description: 'Combined Snow Atlas & Snow SLM tenant health and devices',
    fields: [
      { key: 'platformGroup', label: 'Platform Group', kind: 'dimension' },
      { key: 'hostingBucket', label: 'Hosting / Environment', kind: 'dimension' },
      { key: 'orbitRag', label: 'ORBIT Health RAG', kind: 'dimension' },
      { key: 'attentionStatus', label: 'Attention Status', kind: 'dimension' },
      { key: 'readingStatus', label: 'Reading Status', kind: 'dimension' },
      { key: 'activeDevices', label: 'Active Devices', kind: 'measure' },
      { key: 'reportingDevices', label: 'Reporting Devices', kind: 'measure' },
      { key: 'reportingPct', label: 'Reporting %', kind: 'measure' },
      { key: 'unseen90Days', label: '90+ Days Unseen', kind: 'measure' },
    ],
  },
];

export interface QueryPoint {
  label: string;
  value: number;
  rawCount: number;
  series?: Record<string, number>;
  accountIds?: Set<string>;
  /** Issue #677: the rows that make up this point. */
  records?: DrillRecord[];
}

export interface QueryResult {
  records?: DrillRecord[];
  totalRows: number;
  scalarValue: number;
  scalarSuffix: string;
  points: QueryPoint[];
  seriesKeys: string[];
  tableColumns: string[];
  tableRows: Array<Record<string, string | number>>;
}

interface NormalizedRow {
  accountId?: string;
  accountPlatform?: string;
  accountManaged?: boolean;
  accountHot?: boolean;
  fields: Record<string, string | number | undefined>;
  record?: DrillRecord;
}

function daysBetweenToday(isoDate?: string | null): number | undefined {
  if (!isoDate) return undefined;
  const dt = new Date(isoDate);
  if (Number.isNaN(dt.getTime())) return undefined;
  const now = new Date();
  now.setUTCHours(0, 0, 0, 0);
  dt.setUTCHours(0, 0, 0, 0);
  return Math.round((dt.getTime() - now.getTime()) / 86_400_000);
}

function renewalBucket(r: AccountRenewal): string {
  if (r.expired) return 'Expired';
  const days = daysBetweenToday(r.endDate);
  if (days === undefined) return 'No Date';
  if (days < 0) return 'Overdue';
  if (days <= 30) return '0–30 days';
  if (days <= 90) return '31–90 days';
  if (days <= 180) return '91–180 days';
  return '180+ days';
}

function buildRows(dataset: DatasetKey, bundle: DataBundle): NormalizedRow[] {
  const accountsById = new Map<string, Account>();
  for (const a of bundle.accounts ?? []) accountsById.set(a.id, a);

  switch (dataset) {
    case 'accounts':
      return (bundle.accounts ?? [])
        .filter((a) => !a.isRetired)
        .map((a) => ({
          record: { id: a.id, label: a.name, to: `/accounts/${a.id}` },
          accountId: a.id,
          accountPlatform: a.platform,
          accountManaged: a.isManagedService,
          accountHot: a.isHotCustomer,
          fields: {
            platform: a.platform || 'Unspecified',
            platformLocation: a.platformLocation || 'Unspecified',
            customerType: a.customerType || 'Unspecified',
            managedTier: a.isManagedService ? a.managedServiceType || 'Managed' : 'Unmanaged',
            hotStatus: a.isHotCustomer ? 'HOT' : 'Standard',
            supportOwner: a.samSupportOwner || 'Unassigned',
            billingSchedule: a.billingSchedule || 'Unspecified',
            deviceCount: a.deviceCount ?? 0,
          },
        }));

    case 'cases':
      return (bundle.cases ?? []).map((c) => {
        const acc = accountsById.get(c.accountId);
        const state = c.state || 'Open';
        const isClosed = /closed|resolved|cancel/i.test(state);
        return {
          record: { id: c.id, label: `${c.caseNumber}: ${c.shortDescription}`, to: `/cases/${c.id}` },
          accountId: c.accountId || undefined,
          accountPlatform: acc?.platform,
          accountManaged: acc?.isManagedService,
          accountHot: acc?.isHotCustomer,
          fields: {
            priority: c.priority || 'Unspecified',
            state,
            source: c.isVendorCase ? 'Vendor' : c.caseSource || 'ServiceNow',
            assignmentGroup: c.assignedUser || 'Unassigned',
            statusBucket: isClosed ? 'Closed' : 'Open',
            accountName: c.accountName || acc?.name || 'Unmapped',
            openedMonth: c.openedAt ? c.openedAt.slice(0, 7) : 'Unknown',
          },
        };
      });

    case 'renewals':
      return (bundle.renewals ?? []).map((r) => {
        const acc = accountsById.get(r.accountId);
        return {
          record: { id: r.id, label: r.accountName || acc?.name || r.id, to: `/accounts/${r.accountId}?tab=renewals` },
          accountId: r.accountId || undefined,
          accountPlatform: acc?.platform,
          accountManaged: acc?.isManagedService,
          accountHot: acc?.isHotCustomer,
          fields: {
            statusBucket: renewalBucket(r),
            platform: acc?.platform || 'Unspecified',
            billingSchedule: r.billingSchedule || 'Unspecified',
            dealLength: r.dealLength || 'Unspecified',
            expiredLabel: r.expired ? 'Expired' : 'Active',
            licenseCount: r.licenseCount ?? 0,
            daysUntil: daysBetweenToday(r.endDate),
          },
        };
      });

    case 'projects':
      return (bundle.projects ?? []).map((p) => {
        const acc = accountsById.get(p.accountId);
        return {
          record: { id: p.id, label: p.projectName, to: `/consultancy/${p.id}` },
          accountId: p.accountId || undefined,
          accountPlatform: acc?.platform,
          accountManaged: acc?.isManagedService,
          accountHot: acc?.isHotCustomer,
          fields: {
            status: p.status || 'Active',
            projectType: p.workType || 'Consultancy',
            owner: p.consultant || 'Unassigned',
            accountName: p.accountName || acc?.name || 'Unassigned',
            progressPercent:
              p.status === 'Completed'
                ? 100
                : p.status === 'Awaiting Sign-Off'
                  ? 85
                  : p.status === 'In Progress'
                    ? 50
                    : 10,
          },
        };
      });

    case 'tasks':
      return (bundle.tasks ?? []).map((t) => {
        const rec = t as unknown as Record<string, unknown>;
        return {
          record: { id: t.id, label: t.taskName, to: `/consultancy/${t.projectId}` },
          fields: {
            status: String(t.status || 'Open'),
            priority: String(rec.priority || 'Normal'),
            assignee: String(t.assignedTo || 'Unassigned'),
            effortHours: typeof rec.effortHours === 'number' ? rec.effortHours : 1,
          },
        };
      });

    case 'servers': {
      const serverList = bundle.estate?.servers ?? bundle.servers ?? [];
      return serverList.map((s) => {
        const rag = s.monitorRag ? worstServerStatus(s) : isServerAlerting(s) ? 'Amber' : 'Green';
        const age = formatCheckInAge(s.lastTelemetryAt);
        const isSpe = s.hostingType === 'SPE';
        return {
          record: { id: s.id, label: s.serverName, to: `/estate-health?server=${encodeURIComponent(s.id)}` },
          accountId: s.accountId || undefined,
          fields: {
            monitorRag: rag,
            hostingType: isSpe ? 'SPE Shared' : 'Dedicated',
            speEnvironment: isSpe ? (s.speEnvironment ? `SPE ${s.speEnvironment}` : 'SPE') : 'Dedicated',
            purpose: s.purpose || 'Other',
            checkInState: age.state ?? 'Not monitored',
            owner: s.owner || 'Softcat Owned',
            cpuUsagePercent: s.cpuUsagePercent ?? 0,
            ramGb: s.ramGb ?? 0,
            impactedCount: s.impactedAccounts?.length ?? (s.accountId ? 1 : 0),
          },
        };
      });
    }

    case 'estate': {
      const rows: NormalizedRow[] = [];
      for (const t of bundle.estate?.snowAtlasTenants ?? []) {
        const acc = accountsById.get(t.accountId);
        rows.push({
          record: { id: `atlas-${t.accountId}-${rows.length}`, label: t.accountName, to: `/accounts/${t.accountId}` },
          accountId: t.accountId,
          accountPlatform: 'Snow Atlas',
          accountManaged: acc?.isManagedService,
          accountHot: t.isHotCustomer,
          fields: {
            platformGroup: 'Snow Atlas',
            hostingBucket: t.platformLocation || 'Cloud',
            orbitRag: t.orbitRag || 'Unscored',
            attentionStatus: t.needsAttention ? 'Attention' : 'Healthy',
            readingStatus: t.status,
            activeDevices: t.activeDevices ?? 0,
            reportingDevices: t.reportingDevices ?? 0,
            reportingPct: t.reportingPct ?? 0,
            unseen90Days: t.unseen90Days ?? 0,
          },
        });
      }
      for (const t of bundle.estate?.snowSlmTenants ?? []) {
        const acc = accountsById.get(t.accountId);
        rows.push({
          record: { id: `slm-${t.accountId}-${rows.length}`, label: t.accountName, to: `/accounts/${t.accountId}` },
          accountId: t.accountId,
          accountPlatform: t.platform || 'SLM',
          accountManaged: acc?.isManagedService,
          accountHot: t.isHotCustomer,
          fields: {
            platformGroup: t.isSpeShared ? 'SPE (SLM)' : 'SLM Dedicated',
            hostingBucket: t.isSpeShared ? (t.speEnvironment ? `SPE ${t.speEnvironment}` : 'SPE Shared') : t.platformLocation || 'Dedicated',
            orbitRag: t.orbitRag || 'Unscored',
            attentionStatus: t.needsAttention ? 'Attention' : 'Healthy',
            readingStatus: t.status,
            activeDevices: t.activeDevices ?? 0,
            reportingDevices: t.reportingDevices ?? 0,
            reportingPct: t.reportingPct ?? 0,
            unseen90Days: t.unseen90Days ?? 0,
          },
        });
      }
      if (rows.length === 0) {
        // Fallback when estate endpoint hasn't loaded yet: project accounts directly
        for (const a of (bundle.accounts ?? []).filter((x) => !x.isRetired)) {
          const on = customerPlatforms(a).map((p) => p.toLowerCase());
          const isAtlas = on.includes('snow atlas');
          const isSpe = on.includes('spe');
          const isSlm = on.some((p) => p.includes('slm'));
          if (!isAtlas && !isSpe && !isSlm) continue;
          rows.push({
            record: { id: a.id, label: a.name, to: `/accounts/${a.id}` },
            accountId: a.id,
            accountPlatform: a.platform,
            accountManaged: a.isManagedService,
            accountHot: a.isHotCustomer,
            fields: {
              platformGroup: isAtlas ? 'Snow Atlas' : isSpe ? 'SPE (SLM)' : 'SLM Dedicated',
              hostingBucket: isSpe ? `SPE ${allPlatforms(a).find((p) => p.platform === 'SPE')?.location || '?'}` : a.platformLocation || (isAtlas ? 'Cloud' : 'Dedicated'),
              orbitRag: 'Unscored',
              attentionStatus: 'Healthy',
              readingStatus: 'no-reading',
              activeDevices: a.deviceCount ?? 0,
              reportingDevices: 0,
              reportingPct: 0,
              unseen90Days: 0,
            },
          });
        }
      }
      return rows;
    }
  }
}

function aggregate(values: number[], agg: Aggregation): number {
  if (agg === 'count') return values.length;
  const nums = values.filter((n) => Number.isFinite(n));
  if (nums.length === 0) return 0;
  switch (agg) {
    case 'sum':
      return Math.round(nums.reduce((s, v) => s + v, 0) * 10) / 10;
    case 'avg':
      return Math.round((nums.reduce((s, v) => s + v, 0) / nums.length) * 10) / 10;
    case 'min':
      return Math.min(...nums);
    case 'max':
      return Math.max(...nums);
  }
}

export function runVisualQuery(
  widget: VisualWidgetConfig,
  bundle: DataBundle,
  slicers?: GlobalSlicers,
  crossFilter?: CrossFilterState | null
): QueryResult {
  let rows = buildRows(widget.dataset, bundle);

  // Global slicer bar (Power BI-style)
  if (slicers) {
    const customers = new Map((bundle.accounts ?? []).map((a) => [a.id, a]));
    if (slicers.platform && slicers.platform.toLowerCase() !== 'all') {
      const target = slicers.platform.toLowerCase();
      rows = rows.filter((r) => {
        // Any of the customer's platforms (the row's own platform when it isn't a customer's)
        const account = r.accountId ? customers.get(r.accountId) : undefined;
        if (!r.accountPlatform && !account?.platform) return widget.dataset === 'servers';
        return [r.accountPlatform ?? '', ...(account ? customerPlatforms(account) : [])].some((p) => p.toLowerCase() === target);
      });
    }
    if (slicers.managed === 'yes') {
      rows = rows.filter((r) => r.accountManaged === true);
    } else if (slicers.managed === 'no') {
      rows = rows.filter((r) => r.accountManaged === false);
    }
    if (slicers.hotOnly) {
      rows = rows.filter((r) => r.accountHot === true);
    }
  }

  // Widget-level filter rules
  for (const f of widget.filters ?? []) {
    if (!f.field || !f.value) continue;
    const needle = f.value.trim().toLowerCase();
    rows = rows.filter((r) => {
      const val = String(r.fields[f.field] ?? '').toLowerCase();
      if (f.op === 'eq') return val === needle;
      if (f.op === 'neq') return val !== needle;
      return val.includes(needle);
    });
  }

  // Interactive click-to-cross-filter from sibling visuals
  if (crossFilter) {
    const sameField = crossFilter.dataset === widget.dataset && crossFilter.field === widget.groupBy;
    if (!sameField) {
      if (crossFilter.dataset === widget.dataset) {
        rows = rows.filter((r) => String(r.fields[crossFilter.field] ?? '') === crossFilter.value);
      } else if (crossFilter.accountIds && crossFilter.accountIds.size > 0) {
        const matched = rows.filter((r) => r.accountId && crossFilter.accountIds!.has(r.accountId));
        if (matched.length > 0 || rows.some((r) => Boolean(r.accountId))) {
          rows = matched;
        }
      }
    }
  }

  const measureKey = widget.valueField;
  const extractMetric = (r: NormalizedRow): number => {
    if (widget.aggregation === 'count' || !measureKey) return 1;
    const v = r.fields[measureKey];
    return typeof v === 'number' && Number.isFinite(v) ? v : 0;
  };

  const scalarValue = aggregate(rows.map(extractMetric), widget.aggregation);
  const scalarSuffix = measureKey && /pct|percent/i.test(measureKey) && widget.aggregation === 'avg' ? '%' : '';

  const groupField = widget.groupBy || DATASET_CATALOG.find((d) => d.key === widget.dataset)?.fields[0]?.key || '';
  const groups = new Map<string, NormalizedRow[]>();
  for (const r of rows) {
    const label = String(r.fields[groupField] ?? 'Unspecified') || 'Unspecified';
    const list = groups.get(label);
    if (list) list.push(r);
    else groups.set(label, [r]);
  }

  const seriesSet = new Set<string>();
  const points: QueryPoint[] = [];

  for (const [label, groupRows] of groups.entries()) {
    const accIds = new Set<string>();
    for (const gr of groupRows) {
      if (gr.accountId) accIds.add(gr.accountId);
    }

    let series: Record<string, number> | undefined;
    if (widget.seriesBy) {
      series = {};
      const bySeries = new Map<string, NormalizedRow[]>();
      for (const gr of groupRows) {
        const sk = String(gr.fields[widget.seriesBy] ?? 'Other') || 'Other';
        seriesSet.add(sk);
        const list = bySeries.get(sk);
        if (list) list.push(gr);
        else bySeries.set(sk, [gr]);
      }
      for (const [sk, sr] of bySeries.entries()) {
        series[sk] = aggregate(sr.map(extractMetric), widget.aggregation);
      }
    }

    points.push({
      label,
      value: aggregate(groupRows.map(extractMetric), widget.aggregation),
      rawCount: groupRows.length,
      series,
      accountIds: accIds,
      records: groupRows.flatMap((r) => r.record ?? []),
    });
  }

  const sortBy = widget.sortBy ?? 'value-desc';
  if (sortBy === 'value-desc') points.sort((a, b) => b.value - a.value || a.label.localeCompare(b.label));
  else if (sortBy === 'value-asc') points.sort((a, b) => a.value - b.value || a.label.localeCompare(b.label));
  else points.sort((a, b) => a.label.localeCompare(b.label));

  const limitedPoints = widget.topN && widget.topN > 0 ? points.slice(0, widget.topN) : points;
  const seriesKeys = [...seriesSet].sort((a, b) => a.localeCompare(b));
  const metricLabel =
    widget.aggregation === 'count'
      ? 'Count'
      : `${widget.aggregation.toUpperCase()} (${measureKey ?? 'value'})`;

  return {
    totalRows: rows.length,
    records: rows.flatMap((r) => r.record ?? []),
    scalarValue,
    scalarSuffix,
    points: limitedPoints,
    seriesKeys,
    tableColumns: [groupField || 'Category', metricLabel, 'Share %'],
    tableRows: limitedPoints.map((p) => ({
      [groupField || 'Category']: p.label,
      [metricLabel]: p.value,
      'Share %': scalarValue > 0 ? Math.round((p.value / scalarValue) * 1000) / 10 : 0,
    })),
  };
}

export interface TopologyGroupNode {
  id: string;
  label: string;
  tier: 'cloud' | 'spe' | 'dedicated';
  rag: 'Green' | 'Amber' | 'Red' | 'Gray';
  serverCount: number;
  customerCount: number;
  alertCount: number;
  detail: string;
  items: string[];
}

function worseRag(a: TopologyGroupNode['rag'], b: string | null | undefined): TopologyGroupNode['rag'] {
  if (b === 'Red' || a === 'Red') return 'Red';
  if (b === 'Amber' || a === 'Amber') return 'Amber';
  if (b === 'Green' || a === 'Green') return 'Green';
  return 'Gray';
}

export function buildEstateTopology(bundle: DataBundle): {
  cloud: TopologyGroupNode;
  spe: TopologyGroupNode[];
  dedicated: TopologyGroupNode;
  slmSummary: TopologyGroupNode;
} {
  const servers = bundle.estate?.servers ?? bundle.servers ?? [];
  const atlasTenants = bundle.estate?.snowAtlasTenants ?? [];
  const slmTenants = bundle.estate?.snowSlmTenants ?? [];
  const accounts = (bundle.accounts ?? []).filter((a) => !a.isRetired);

  // Cloud Snow Atlas node
  let cloudRag: TopologyGroupNode['rag'] = atlasTenants.length > 0 ? 'Green' : 'Gray';
  let cloudAlerts = 0;
  for (const t of atlasTenants) {
    if (t.needsAttention) cloudAlerts++;
    if (t.orbitRag === 'Red') cloudRag = worseRag(cloudRag, 'Red');
    else if (t.orbitRag === 'Amber' || t.needsAttention) cloudRag = worseRag(cloudRag, 'Amber');
  }
  const atlasCount =
    atlasTenants.length > 0
      ? atlasTenants.length
      : accounts.filter((a) => customerPlatforms(a).includes('Snow Atlas')).length;

  const cloud: TopologyGroupNode = {
    id: 'cloud-atlas',
    label: 'Snow Atlas Cloud',
    tier: 'cloud',
    rag: cloudRag,
    serverCount: 0,
    customerCount: atlasCount,
    alertCount: cloudAlerts,
    detail: atlasCount > 0 ? `${atlasCount} tenant${atlasCount === 1 ? '' : 's'} · ${cloudAlerts} alert${cloudAlerts === 1 ? '' : 's'}` : 'No Atlas tenants',
    items: atlasTenants.slice(0, 4).map((t) => t.accountName),
  };

  // Shared SPE environment stacks (2-5)
  const speMap = new Map<string, TopologyGroupNode>();
  for (const env of ['2', '3', '4', '5']) {
    const envServers = servers.filter((s) => s.hostingType === 'SPE' && s.speEnvironment === env);
    const envSummary = bundle.estate?.speEnvironments?.find((e) => e.speEnvironment === env);
    const envAccounts = accounts.filter((a) => isOnSpe(a, env));
    if (envServers.length === 0 && !envSummary && envAccounts.length === 0) continue;

    const rag: TopologyGroupNode['rag'] = envSummary
      ? (envSummary.worstRag as TopologyGroupNode['rag'])
      : envServers.reduce<TopologyGroupNode['rag']>(
          (acc, s) => worseRag(acc, s.monitorRag ? worstServerStatus(s) : 'Green'),
          envServers.length > 0 ? 'Green' : 'Gray'
        );
    const alertCount = envSummary?.activeIssueCount ?? envServers.filter((s) => isServerAlerting(s)).length;
    const customerCount = envSummary?.customerCount ?? envAccounts.length;
    speMap.set(env, {
      id: `spe-${env}`,
      label: `SPE ${env}`,
      tier: 'spe',
      rag,
      serverCount: envServers.length,
      customerCount,
      alertCount,
      detail: `${envServers.length} srv · ${customerCount} cust`,
      items: envServers.slice(0, 3).map((s) => s.serverName),
    });
  }

  // Dedicated server stack node
  const dedicatedServers = servers.filter((s) => (s.hostingType ?? 'Dedicated') !== 'SPE');
  let dedRag: TopologyGroupNode['rag'] = dedicatedServers.length > 0 ? 'Green' : 'Gray';
  let dedAlerts = 0;
  const dedCustomers = new Set<string>();
  for (const s of dedicatedServers) {
    if (isServerAlerting(s)) dedAlerts++;
    dedRag = worseRag(dedRag, s.monitorRag ? worstServerStatus(s) : 'Green');
    if (s.accountId) dedCustomers.add(s.accountId);
    for (const imp of s.impactedAccounts ?? []) dedCustomers.add(imp.id);
  }
  const dedicated: TopologyGroupNode = {
    id: 'dedicated-stack',
    label: 'Dedicated Stacks',
    tier: 'dedicated',
    rag: dedRag,
    serverCount: dedicatedServers.length,
    customerCount: dedCustomers.size,
    alertCount: dedAlerts,
    detail: `${dedicatedServers.length} srv · ${dedAlerts} alert${dedAlerts === 1 ? '' : 's'}`,
    items: dedicatedServers.slice(0, 4).map((s) => s.serverName),
  };

  // Snow SLM Summary node
  let slmRag: TopologyGroupNode['rag'] = slmTenants.length > 0 ? 'Green' : 'Gray';
  let slmAlerts = 0;
  for (const t of slmTenants) {
    if (t.needsAttention) slmAlerts++;
    if (t.orbitRag === 'Red') slmRag = worseRag(slmRag, 'Red');
    else if (t.orbitRag === 'Amber' || t.needsAttention) slmRag = worseRag(slmRag, 'Amber');
  }
  const slmCount =
    slmTenants.length > 0
      ? slmTenants.length
      : accounts.filter((a) => customerPlatforms(a).some((p) => ['slm', 'spe'].includes(p.toLowerCase()))).length;

  const slmSummary: TopologyGroupNode = {
    id: 'slm-summary',
    label: 'Snow SLM / SPE API',
    tier: 'spe',
    rag: slmRag,
    serverCount: 0,
    customerCount: slmCount,
    alertCount: slmAlerts,
    detail: `${slmCount} customer${slmCount === 1 ? '' : 's'} · ${slmAlerts} alert${slmAlerts === 1 ? '' : 's'}`,
    items: slmTenants.slice(0, 4).map((t) => t.accountName),
  };

  return {
    cloud,
    spe: [...speMap.values()],
    dedicated,
    slmSummary,
  };
}

export function parsePageLayout(layoutJson?: string | null): PageLayoutConfig | null {
  if (!layoutJson || !layoutJson.trim()) return null;
  try {
    const parsed = JSON.parse(layoutJson) as Partial<PageLayoutConfig>;
    if (!parsed || typeof parsed !== 'object') return null;
    const widgets = Array.isArray(parsed.widgets) ? parsed.widgets : [];
    return {
      version: 1,
      columns: parsed.columns === 1 || parsed.columns === 2 || parsed.columns === 3 ? parsed.columns : 3,
      density: parsed.density === 'compact' ? 'compact' : 'standard',
      placement: parsed.placement === 'bottom' ? 'bottom' : 'top',
      hiddenSections: Array.isArray(parsed.hiddenSections)
        ? parsed.hiddenSections.filter((s): s is string => typeof s === 'string')
        : [],
      sectionOrder: Array.isArray(parsed.sectionOrder)
        ? parsed.sectionOrder.filter((s): s is string => typeof s === 'string')
        : [],
      widgets: widgets.filter(
        (w): w is VisualWidgetConfig =>
          Boolean(w) &&
          typeof w === 'object' &&
          typeof w.id === 'string' &&
          typeof w.title === 'string' &&
          typeof w.visualType === 'string' &&
          typeof w.dataset === 'string'
      ),
    };
  } catch {
    return null;
  }
}

export const STARTER_REPORT_TEMPLATES: CustomReportDefinition[] = [
  {
    id: 'tpl-executive-estate',
    name: 'Executive Estate Overview',
    description: 'Platform mix, hosted Dedicated/SPE topology, Snow SLM & Atlas health, and open workload.',
    visibility: 'Shared',
    pages: [
      {
        id: 'pg-exec-overview',
        title: 'Overview',
        description: 'Cross-estate snapshot across customers, servers, and cases.',
        widgets: [
          {
            id: 'w-exec-cust',
            title: 'Active Customers',
            subtitle: 'Non-retired customers',
            visualType: 'kpi',
            dataset: 'accounts',
            aggregation: 'count',
            span: 4,
            palette: 'brand',
          },
          {
            id: 'w-exec-open-cases',
            title: 'Open Cases',
            subtitle: 'Active ServiceNow & vendor items',
            visualType: 'kpi',
            dataset: 'cases',
            aggregation: 'count',
            filters: [{ field: 'statusBucket', op: 'eq', value: 'Open' }],
            span: 4,
            palette: 'warm',
          },
          {
            id: 'w-exec-servers',
            title: 'Hosted Servers',
            subtitle: 'Dedicated & SPE nodes',
            visualType: 'kpi',
            dataset: 'servers',
            aggregation: 'count',
            span: 4,
            palette: 'cool',
          },
          {
            id: 'w-exec-plat-donut',
            title: 'Customers by Platform',
            subtitle: 'Click a slice to cross-filter',
            visualType: 'donut',
            dataset: 'accounts',
            groupBy: 'platform',
            aggregation: 'count',
            span: 6,
            palette: 'brand',
            showLegend: true,
          },
          {
            id: 'w-exec-cases-bar',
            title: 'Cases by Priority',
            subtitle: 'All loaded cases',
            visualType: 'bar',
            dataset: 'cases',
            groupBy: 'priority',
            aggregation: 'count',
            span: 6,
            palette: 'rag',
            showValues: true,
          },
        ],
      },
      {
        id: 'pg-exec-estate',
        title: 'Server & SLM Health',
        description: 'Live estate architecture diagram and device coverage across hosted & cloud.',
        widgets: [
          {
            id: 'w-exec-topo',
            title: 'Estate Architecture Topology',
            subtitle: 'Snow Atlas cloud, shared SPE (2–5) and Dedicated stacks',
            visualType: 'topology',
            dataset: 'estate',
            aggregation: 'count',
            span: 12,
            palette: 'rag',
          },
          {
            id: 'w-exec-srv-rag',
            title: 'Hosted Server Health RAG',
            visualType: 'donut',
            dataset: 'servers',
            groupBy: 'monitorRag',
            aggregation: 'count',
            span: 4,
            palette: 'rag',
            showLegend: true,
          },
          {
            id: 'w-exec-dev-bar',
            title: 'Devices by Platform Group',
            visualType: 'horizontal-bar',
            dataset: 'estate',
            groupBy: 'platformGroup',
            valueField: 'activeDevices',
            aggregation: 'sum',
            span: 8,
            palette: 'cool',
            showValues: true,
          },
        ],
      },
    ],
  },
  {
    id: 'tpl-support-cases',
    name: 'Cases & Workload',
    description: 'Case priority breakdown, source mix, monthly trend, and team queues.',
    visibility: 'Shared',
    pages: [
      {
        id: 'pg-case-summary',
        title: 'Case Analytics',
        widgets: [
          {
            id: 'w-case-stacked',
            title: 'Cases by Priority & State',
            visualType: 'stacked-bar',
            dataset: 'cases',
            groupBy: 'priority',
            seriesBy: 'statusBucket',
            aggregation: 'count',
            span: 8,
            palette: 'brand',
            showLegend: true,
          },
          {
            id: 'w-case-source',
            title: 'Cases by Source',
            visualType: 'donut',
            dataset: 'cases',
            groupBy: 'source',
            aggregation: 'count',
            span: 4,
            palette: 'cool',
            showLegend: true,
          },
          {
            id: 'w-case-trend',
            title: 'Monthly Case Volume',
            visualType: 'area',
            dataset: 'cases',
            groupBy: 'openedMonth',
            aggregation: 'count',
            sortBy: 'label-asc',
            span: 8,
            palette: 'brand',
            showValues: true,
          },
          {
            id: 'w-case-table',
            title: 'Top Customers by Case Count',
            visualType: 'table',
            dataset: 'cases',
            groupBy: 'accountName',
            aggregation: 'count',
            topN: 8,
            span: 4,
          },
        ],
      },
    ],
  },
  {
    id: 'tpl-renewals',
    name: 'Renewals & Commercial Pipeline',
    description: 'Renewal buckets, licences by platform, and billing schedules.',
    visibility: 'Shared',
    pages: [
      {
        id: 'pg-ren-main',
        title: 'Renewals',
        widgets: [
          {
            id: 'w-ren-bucket',
            title: 'Renewals by Time Horizon',
            visualType: 'bar',
            dataset: 'renewals',
            groupBy: 'statusBucket',
            aggregation: 'count',
            span: 6,
            palette: 'rag',
            showValues: true,
          },
          {
            id: 'w-ren-lic',
            title: 'Licences by Platform',
            visualType: 'horizontal-bar',
            dataset: 'renewals',
            groupBy: 'platform',
            valueField: 'licenseCount',
            aggregation: 'sum',
            span: 6,
            palette: 'brand',
            showValues: true,
          },
          {
            id: 'w-ren-bill',
            title: 'Billing Schedule Mix',
            visualType: 'donut',
            dataset: 'renewals',
            groupBy: 'billingSchedule',
            aggregation: 'count',
            span: 6,
            palette: 'cool',
            showLegend: true,
          },
          {
            id: 'w-ren-deal',
            title: 'Deal Length Breakdown',
            visualType: 'table',
            dataset: 'renewals',
            groupBy: 'dealLength',
            valueField: 'licenseCount',
            aggregation: 'sum',
            span: 6,
          },
        ],
      },
    ],
  },
  {
    id: 'tpl-blank',
    name: 'Blank Report',
    description: 'Start from an empty canvas and add charts, diagrams, or tables.',
    visibility: 'Personal',
    pages: [
      {
        id: 'pg-blank-1',
        title: 'Page 1',
        widgets: [],
      },
    ],
  },
];
