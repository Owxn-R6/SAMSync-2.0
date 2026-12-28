// Snow Atlas, as ORBIT does it: a customer's connection names a region (never a typed address), a tenant ID and an
// application registration. The admin console only tests it, step by step. The automation engine stores what it reads,
// and ORBIT works out the technical health score from that.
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

// KEEP IN STEP: the step names in Test() in orbit/src/Orbit.Core/SnowAtlas.cs. Shown while waiting, then replaced by the real answers
export const TEST_STEPS = ['Sign in', 'Devices and scans', 'Extender names', 'Extenders', 'SaaS and cloud connectors', 'Container connectors'];

// The read permissions the application registration needs, and what each one feeds
export const PERMISSIONS: ReadonlyArray<readonly [string, string]> = [
  ['sam.computer.r', 'Devices and scans'],
  ['appmanagement.clients.r', 'Extenders'],
  ['id.applications.r', 'Extender and container names'],
  ['saas.connectors.r', 'SaaS and cloud connectors'],
  ['sam.containers.health.r', 'Container connectors'],
  ['sam.license.r', 'Licences as customer products (only when switched on)'],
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

export function regionLabel(region: string | null | undefined): string {
  if (region === DEMO_REGION) return 'Made-up Snow Atlas';
  return SNOW_ATLAS_REGIONS.find(([r]) => r === region)?.[1] ?? 'Unknown region';
}

// Same rule as the API (2 to 100 letters, digits, dots, dashes or underscores), so the box can say so before saving
export function isValidTenantId(tenant: string): boolean {
  return /^[A-Za-z0-9._-]{2,100}$/.test(tenant);
}

export interface SnowAtlasStep {
  name: string;
  permission: string | null;
  required: boolean;
  state: 'ok' | 'bad' | 'skip' | string;
  text: string;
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
