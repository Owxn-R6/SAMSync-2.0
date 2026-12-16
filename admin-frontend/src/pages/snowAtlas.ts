// Snow Atlas, as ORBIT does it: a customer's connection names a region (never a typed address), a tenant ID and an
// application registration. The admin console tests it step by step, reads it, and shows ORBIT's technical health score.
// The rules that matter are enforced in the API (SnowAtlasRegions.cs, SnowAtlasHealthAdapter.cs). These only shape the page.

// KEEP IN STEP: SnowAtlasRegions.cs (backend/SamSyncOrbit.Connectors/Catalog), Regions in orbit/src/Orbit.Core/OrbitStore.cs
// and REGIONS in orbit/web/northstar/pages/sources/snow-atlas-connection.js
export const SNOW_ATLAS_REGIONS: ReadonlyArray<readonly [string, string]> = [
  ['westeurope', 'West Europe'],
  ['uksouth', 'UK South'],
  ['eastus2', 'East US 2'],
  ['australiasoutheast', 'Australia Southeast'],
];
export const DEMO_REGION = 'demo';
export const DEMO_BASE_URL = 'https://made-up-atlas.invalid';
export const TECHNICAL_HEALTH = 'technical_health';

// KEEP IN STEP: SnowAtlasConnectionSettings.cs and WINDOWS in ORBIT's technical-health.js
export const REPORTING_DAYS = [7, 14, 30] as const;
export const DEFAULT_TARGET_PCT = 70;
export const DEFAULT_REPORTING_DAYS = 7;

// KEEP IN STEP: the step names in Test() in orbit/src/Orbit.Core/SnowAtlas.cs. Shown while waiting, then replaced by the real answers
export const TEST_STEPS = ['Sign in', 'Devices and scans', 'Extender names', 'Extenders', 'SaaS and cloud connectors', 'Container connectors'];

// The read permissions the application registration needs, and what each one feeds
export const PERMISSIONS: ReadonlyArray<readonly [string, string]> = [
  ['sam.computer.r', 'Devices and scans'],
  ['appmanagement.clients.r', 'Extenders'],
  ['id.applications.r', 'Extender and container names'],
  ['saas.connectors.r', 'SaaS and cloud connectors'],
  ['sam.containers.health.r', 'Container connectors'],
];

// The made-up Snow Atlas's fictional customers (orbit/demo/fake-atlas/scenarios.json). Only the demo region accepts these
export const DEMO_TENANTS = ['contoso', 'litware', 'northwind', 'woodgrove', 'tailspin', 'wideworld', 'fabrikam', 'adventure', 'proseware', 'harbourlane', 'oakfield', 'penrose', 'quayside', 'redwood'];
export const demoDetails = (key: string) => ({ tenantId: `t-${key}`, clientId: `demo-${key}`, clientSecret: `demo-secret-${key}` });

export function baseUrlFor(region: string): string {
  return region === DEMO_REGION ? DEMO_BASE_URL : `https://${region}.snowsoftware.io`;
}

// The region a saved base URL points at, or null when it isn't one of ours (an old or hand-typed address)
export function regionFor(baseUrl: string | null | undefined): string | null {
  const url = (baseUrl ?? '').trim().replace(/\/+$/, '').toLowerCase();
  if (url === DEMO_BASE_URL) return DEMO_REGION;
  return SNOW_ATLAS_REGIONS.find(([r]) => url === `https://${r}.snowsoftware.io`)?.[0] ?? null;
}

// Target and reporting window from a connection's metadata JSON, falling back to ORBIT's defaults
export function settingsFrom(metadataJson: string | null | undefined): { targetPct: number; reportingDays: number } {
  let raw: { targetPct?: unknown; reportingDays?: unknown } = {};
  try {
    const parsed: unknown = JSON.parse(metadataJson || '{}');
    if (parsed && typeof parsed === 'object') raw = parsed as typeof raw;
  } catch {
    // Not JSON: use the defaults
  }
  const days = Number(raw.reportingDays);
  return {
    targetPct: typeof raw.targetPct === 'number' ? clampTarget(raw.targetPct) : DEFAULT_TARGET_PCT,
    reportingDays: (REPORTING_DAYS as readonly number[]).includes(days) ? days : DEFAULT_REPORTING_DAYS,
  };
}

export function regionLabel(region: string | null | undefined): string {
  if (region === DEMO_REGION) return 'Made-up Snow Atlas';
  return SNOW_ATLAS_REGIONS.find(([r]) => r === region)?.[1] ?? 'Unknown region';
}

// Same rule as the API (2 to 100 letters, digits, dots, dashes or underscores), so the box can say so before saving
export function isValidTenantId(tenant: string): boolean {
  return /^[A-Za-z0-9._-]{2,100}$/.test(tenant);
}

export function clampTarget(n: number): number {
  return Number.isFinite(n) ? Math.min(100, Math.max(1, Math.round(n))) : DEFAULT_TARGET_PCT;
}

export function settingsJson(targetPct: number, reportingDays: number): string {
  const days = (REPORTING_DAYS as readonly number[]).includes(reportingDays) ? reportingDays : DEFAULT_REPORTING_DAYS;
  return JSON.stringify({ targetPct: clampTarget(targetPct), reportingDays: days });
}

export interface SnowAtlasStep {
  name: string;
  permission: string | null;
  required: boolean;
  state: 'ok' | 'bad' | 'skip' | string;
  text: string;
}

export interface HealthPart {
  key: string;
  name: string;
  max: number;
  got: number | null;
  note: string;
}

export interface HealthFix {
  text: string;
  level: 'red' | 'amber' | 'info' | string;
  points: number;
  key: string;
  title: string;
}

export interface AgentVersion {
  version: string;
  devices: number;
  pct: number;
  current: string | null;
  support: string;
  supportLabel: string;
}

export interface HealthSummary {
  score?: number | null;
  band?: 'green' | 'amber' | 'red' | 'unknown' | string;
  capped?: boolean;
  target?: number;
  reportingPct?: number | null;
  devices?: number | null;
  reporting?: number | null;
  days?: number;
  old90?: number | null;
  trend?: number | null;
  parts?: HealthPart[];
  fixes?: HealthFix[];
  extenders?: Array<{ name: string; disabled: boolean; status: string; release: string | null; lastHeartbeat: string | null }>;
  connectors?: Array<{ name: string; type: string; kind: string; settings: string | null; sync: string; lastSync: string | null; message: string | null; archived: boolean }>;
  agentVersions?: AgentVersion[];
  latestExtender?: string;
}

export interface SnowAtlasCustomer {
  connectionId: string;
  connectionName: string;
  accountId: string | null;
  accountName: string | null;
  region: string | null;
  tenantId: string | null;
  isEnabled: boolean;
  hasCredentials: boolean;
  clientIdDisplay: string | null;
  lastTestStatus: string | null;
  lastTestedAt: string | null;
  lastError: string | null;
  targetPct: number;
  reportingDays: number;
  dataset: { id: string; isEnabled: boolean; pollingIntervalMinutes: number; lastPolledAt: string | null; lastPollStatus: string | null; lastError: string | null } | null;
  health: { checkId: string; checkedAt: string; status: string; summary: HealthSummary } | null;
  history: Array<{ date: string; score: number | null }>;
}

export interface SnowAtlasListResponse {
  customers: SnowAtlasCustomer[];
  regions: string[];
  demoRegion: string;
  datasetKey: string;
}

// [pill class, words] for where a customer's connection stands. The order matters: a failed read says so even if an older score exists
export function connectionState(c: SnowAtlasCustomer): [string, string] {
  if (!c.isEnabled) return ['pill-muted', 'Switched off'];
  if (!c.hasCredentials) return ['pill-amber', 'Needs details'];
  if (c.dataset?.lastPollStatus === 'Failed' || c.dataset?.lastPollStatus === 'Blocked') return ['pill-red', "Can't read"];
  if (c.lastTestStatus === 'Failed' || c.lastTestStatus === 'Blocked') return ['pill-red', "Can't connect"];
  if (!c.dataset) return ['pill-amber', 'Not reading'];
  if (!c.health) return ['pill-amber', 'Not read yet'];
  return ['pill-green', 'Connected'];
}

export function bandPill(band: string | undefined | null): string {
  switch (band) {
    case 'green':
      return 'pill-green';
    case 'amber':
      return 'pill-amber';
    case 'red':
      return 'pill-red';
    default:
      return 'pill-muted';
  }
}

export function trendText(trend: number | null | undefined): string {
  if (trend === null || trend === undefined) return '';
  if (trend === 0) return 'no change this week';
  return `${trend > 0 ? '▲' : '▼'} ${Math.abs(trend)} this week`;
}

// What a test result means. KEEP IN STEP: CONN_SAY in ORBIT's snow-atlas-connection.js
export function testVerdict(steps: SnowAtlasStep[] | null | undefined, succeeded: boolean): 'ok' | 'part' | 'bad' {
  if (!succeeded) return 'bad';
  return (steps ?? []).some((s) => s.state === 'bad') ? 'part' : 'ok';
}

export const VERDICT_TEXT = {
  ok: 'Everything the health score needs is there.',
  part: 'It connects, but something is missing. The score uses what it can read.',
  bad: "This connection can't be used yet.",
} as const;
