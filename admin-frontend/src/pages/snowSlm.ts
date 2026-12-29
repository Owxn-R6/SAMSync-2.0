// Helpers for Snow License Manager (SLM 9 / SPE) connections in the Admin Console.
// Mirrors snowAtlas.ts so both platforms share the same step-by-step test and read preview experience.

// KEEP IN STEP: TestConnectionAsync in backend/SamSyncOrbit.Connectors/Adapters/SnowSlmConnectorAdapter.cs
export const SLM_TEST_STEPS = [
  'Sign in',
  'Customers',
  'Devices and scans',
  'Users',
  'Applications',
  'Licences',
] as const;

// KEEP IN STEP: AllowedReportingDays in backend/SamSyncOrbit.Connectors/Catalog/SnowSlmConnectionSettings.cs
export const SLM_REPORTING_DAYS = [7, 14, 30] as const;

export const SLM_PERMISSIONS: ReadonlyArray<readonly [string, string]> = [
  ['API Users role', 'Read-only HTTP Basic access to the SLM Web API (no portal login)'],
  ['Customers', 'Discover customer IDs (CIDs) on Dedicated SLM or Shared SPE'],
  ['Computers', 'Active/quarantined device counts, scan dates, OS family and agent versions'],
  ['Users', 'Total user count (optional)'],
  ['Applications', 'Total application count (optional)'],
  ['Licences', 'Total licence count and optional import into customer products'],
];

export interface SlmSettings {
  targetPct: number;
  reportingDays: number;
  readLicences: boolean;
}

export const DEFAULT_SLM_SETTINGS: SlmSettings = {
  targetPct: 70,
  reportingDays: 7,
  readLicences: false,
};

function readObject(metadataJson: string | null | undefined): Record<string, unknown> {
  if (!metadataJson || !metadataJson.trim()) return {};
  try {
    const parsed: unknown = JSON.parse(metadataJson);
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
      ? (parsed as Record<string, unknown>)
      : {};
  } catch {
    return {};
  }
}

export function parseSlmMeta(metadataJson: string | null | undefined): SlmSettings {
  const obj = readObject(metadataJson);
  const rawTarget = typeof obj.targetPct === 'number' ? Math.round(obj.targetPct) : DEFAULT_SLM_SETTINGS.targetPct;
  const targetPct = rawTarget >= 1 && rawTarget <= 100 ? rawTarget : DEFAULT_SLM_SETTINGS.targetPct;
  const rawDays = typeof obj.reportingDays === 'number' ? obj.reportingDays : DEFAULT_SLM_SETTINGS.reportingDays;
  const reportingDays = (SLM_REPORTING_DAYS as readonly number[]).includes(rawDays)
    ? rawDays
    : DEFAULT_SLM_SETTINGS.reportingDays;
  const readLicences = obj.readLicences === true;
  return { targetPct, reportingDays, readLicences };
}

export function mergeSlmMeta(metadataJson: string | null | undefined, patch: Partial<SlmSettings>): string {
  const obj = readObject(metadataJson);
  const next = { ...obj, ...patch };
  return JSON.stringify(next, null, 2);
}
