import type {
  DocumentAgent,
  DocumentSections,
  DocumentSnapshotSummary,
  HealthStatus,
  MasterServer,
  SamDocument,
} from '../../types';

export const DOC_TABS = [
  'details', 'preview', 'history', 'signoff', 'overview', 'advice', 'servers', 'smacc', 'atlas', 'currency',
  'connectors', 'users', 'agents', 'utilisation', 'modules',
] as const;
export type DocTab = (typeof DOC_TABS)[number];

/** What every editable tab gets from the page. */
export interface DocTabProps {
  draft: SamDocument;
  canEdit: boolean;
  patch: (fields: Partial<SamDocument>) => void;
}

/** Free-text agent detail fields printed in the buildsheet's Snow Agent Detail Record. */
export const AGENT_TEXT_FIELDS: [keyof DocumentAgent, string][] = [
  ['siteName', 'Site Name'],
  ['proxyAddress', 'Proxy Address'],
  ['sslCertificate', 'SSL Certificate'],
  ['meteringDays', 'Metering Days'],
  ['meteringTimings', 'Metering Timings'],
  ['includeLocations', 'Specific Include Locations'],
  ['includeFileTypes', 'Specific Include File Types'],
  ['excludeLocations', 'Specific Exclude Locations'],
  ['additionalPackages', 'Additional Packages Required'],
];

export const MODULE_TOGGLES: { key: keyof DocumentSections; label: string; tabId?: DocTab }[] = [
  { key: 'includeCoverLogo', label: 'Include Cover Logo' },
  { key: 'includeSignOff', label: 'Include Sign Off', tabId: 'signoff' },
  { key: 'includeCustomerOverview', label: 'Include Customer Overview', tabId: 'overview' },
  { key: 'includeSnowServers', label: 'Include Snow Servers', tabId: 'servers' },
  { key: 'includeSmaccSettings', label: 'Include SMACC Settings', tabId: 'smacc' },
  { key: 'includeAtlasPlatformSettings', label: 'Include Atlas Platform Settings', tabId: 'atlas' },
  { key: 'includeCurrencyManagement', label: 'Include Currency Management', tabId: 'currency' },
  { key: 'includeSimConnectors', label: 'Include SIM Connectors', tabId: 'connectors' },
  { key: 'includeUsers', label: 'Include Users', tabId: 'users' },
  { key: 'includeSnowAgents', label: 'Include Snow Agents', tabId: 'agents' },
  { key: 'includeAdditionalModules', label: 'Include Additional Modules', tabId: 'modules' },
  { key: 'includeHealthcheckAdvice', label: 'Include Healthcheck Advice', tabId: 'advice' },
  { key: 'includePlatformUtilisation', label: 'Include Platform Utilisation', tabId: 'utilisation' },
];

export const SERVER_PURPOSES: MasterServer['purpose'][] = [
  'SLM',
  'Snow Inventory Server',
  'Snow DB',
  'Snow Gateway',
  'SIM',
  'Snow Extender',
];

export const lockedLabel = (snapshots: DocumentSnapshotSummary[], frozenId?: string | null): string => {
  const snap = snapshots.find((s) => s.id === frozenId);
  return snap?.versionLabel ? ` v${snap.versionLabel}` : '';
};

export const formatBytes = (bytes?: number | null) => {
  if (!bytes || bytes <= 0) return '—';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
};

export const ragBadge = (s: HealthStatus) =>
  s === 'Green' ? 'badge-green' : s === 'Amber' ? 'badge-amber' : 'badge-red';

/** The template's custom field answers, as strings; bad JSON reads as none. */
export const parseCustomFields = (json: string | null | undefined): Record<string, string> => {
  try {
    const parsed = JSON.parse(json || '{}') as unknown;
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      return Object.fromEntries(
        Object.entries(parsed as Record<string, unknown>).map(([k, v]) => [k, String(v ?? '')])
      );
    }
  } catch {
    // fall through
  }
  return {};
};

/** Applies an edit and keeps the computed consultancy-day total in step. */
export const mergeDraft = (prev: SamDocument, fields: Partial<SamDocument>): SamDocument => {
  const merged = { ...prev, ...fields };
  merged.totalConsultancyDays =
    Number(merged.daysInBusinessHours || 0) + Number(merged.daysOutOfHours || 0);
  return merged;
};

/** Replaces the item with the same id, or adds it at the end. */
export const upsertById = <T extends { id: string }>(list: T[], item: T): T[] =>
  list.some((x) => x.id === item.id) ? list.map((x) => (x.id === item.id ? item : x)) : [...list, item];

export const newServer = (draft: SamDocument): MasterServer => ({
  id: '',
  serverName: '',
  accountId: draft.accountId,
  accountName: draft.accountName,
  owner: 'Softcat Owned',
  purpose: 'SLM',
  hostingType: 'Dedicated',
  speEnvironment: null,
  applicationVersion: '',
  operatingSystem: '',
  cpuSpec: '',
  ramGb: 0,
  diskStorageSummary: '',
  backupMethod: 'Druva',
  backupFrequency: '',
  backupRetentionPeriod: '',
  hardwareSpecStatus: 'Green',
  hardwareSpecComment: '',
  applicationVersionStatus: 'Green',
  applicationVersionComment: '',
  cpuUsagePercent: 0,
  ramUsageGb: 0,
  drives: [],
  services: [],
  automations: [],
});
