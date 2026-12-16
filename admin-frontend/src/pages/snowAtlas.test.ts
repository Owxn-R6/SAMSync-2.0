import { describe, expect, it } from 'vitest';
import {
  baseUrlFor,
  clampTarget,
  connectionState,
  DEMO_BASE_URL,
  isValidTenantId,
  regionFor,
  settingsFrom,
  settingsJson,
  SnowAtlasCustomer,
  testVerdict,
  trendText,
} from './snowAtlas';

const customer = (over: Partial<SnowAtlasCustomer> = {}): SnowAtlasCustomer => ({
  connectionId: 'c1',
  connectionName: 'Contoso Snow Atlas',
  accountId: 'a1',
  accountName: 'Contoso',
  region: 'uksouth',
  tenantId: 't-contoso',
  isEnabled: true,
  hasCredentials: true,
  clientIdDisplay: 'demo-contoso',
  lastTestStatus: 'Succeeded',
  lastTestedAt: null,
  lastError: null,
  targetPct: 70,
  reportingDays: 7,
  dataset: { id: 'd1', isEnabled: true, pollingIntervalMinutes: 1440, lastPolledAt: null, lastPollStatus: 'Succeeded', lastError: null },
  health: { checkId: 'h1', checkedAt: '2026-12-16T07:00:00Z', status: 'Healthy', summary: { score: 80, band: 'green' } },
  history: [],
  ...over,
});

describe('snowAtlas', () => {
  it('builds only region addresses', () => {
    expect(baseUrlFor('uksouth')).toBe('https://uksouth.snowsoftware.io');
    expect(baseUrlFor('demo')).toBe(DEMO_BASE_URL);
  });

  it('checks tenant IDs the same way as the API', () => {
    expect(isValidTenantId('t-contoso')).toBe(true);
    expect(isValidTenantId('x')).toBe(false);
    expect(isValidTenantId('../t')).toBe(false);
    expect(isValidTenantId('t contoso')).toBe(false);
  });

  it('keeps the scoring settings inside what the engine accepts', () => {
    expect(JSON.parse(settingsJson(250, 9))).toEqual({ targetPct: 100, reportingDays: 7 });
    expect(JSON.parse(settingsJson(60, 30))).toEqual({ targetPct: 60, reportingDays: 30 });
    expect(clampTarget(Number.NaN)).toBe(70);
  });

  it('says where a connection stands, failures first', () => {
    expect(connectionState(customer())[1]).toBe('Connected');
    expect(connectionState(customer({ hasCredentials: false }))[1]).toBe('Needs details');
    expect(connectionState(customer({ dataset: null }))[1]).toBe('Not reading');
    expect(connectionState(customer({ lastTestStatus: 'Failed' }))[1]).toBe("Can't connect");
    expect(connectionState(customer({ dataset: { ...customer().dataset!, lastPollStatus: 'Failed' } }))[1]).toBe("Can't read");
    expect(connectionState(customer({ isEnabled: false }))[1]).toBe('Switched off');
  });

  it('turns test steps into a verdict', () => {
    expect(testVerdict([{ name: 'Sign in', permission: null, required: true, state: 'ok', text: '' }], true)).toBe('ok');
    expect(testVerdict([{ name: 'SaaS', permission: 'saas.connectors.r', required: false, state: 'bad', text: '' }], true)).toBe('part');
    expect(testVerdict([], false)).toBe('bad');
  });

  it('writes the trend in words', () => {
    expect(trendText(null)).toBe('');
    expect(trendText(0)).toBe('no change this week');
    expect(trendText(-4)).toBe('▼ 4 this week');
  });
});

describe('reading a saved Snow Atlas connection back into the form', () => {
  it('finds the region from the saved address, and nothing for other addresses', () => {
    expect(regionFor('https://uksouth.snowsoftware.io')).toBe('uksouth');
    expect(regionFor('https://westeurope.snowsoftware.io/')).toBe('westeurope');
    expect(regionFor(DEMO_BASE_URL)).toBe('demo');
    expect(regionFor('https://eu.snowsoftware.io/api')).toBeNull();
    expect(regionFor('https://uksouth.snowsoftware.io.evil.example')).toBeNull();
    expect(regionFor(null)).toBeNull();
  });

  it('reads target and window from metadata, falling back to the defaults', () => {
    expect(settingsFrom('{"targetPct":85,"reportingDays":14}')).toEqual({ targetPct: 85, reportingDays: 14 });
    expect(settingsFrom('{"targetPct":500,"reportingDays":9}')).toEqual({ targetPct: 100, reportingDays: 7 });
    expect(settingsFrom('not json')).toEqual({ targetPct: 70, reportingDays: 7 });
    expect(settingsFrom(undefined)).toEqual({ targetPct: 70, reportingDays: 7 });
  });
});
