import { describe, expect, it } from 'vitest';
import { DEFAULT_SLM_SETTINGS, mergeSlmMeta, parseSlmMeta, SLM_TEST_STEPS } from './snowSlm';

describe('snowSlm helpers', () => {
  it('returns defaults for empty or malformed metadata JSON', () => {
    expect(parseSlmMeta(null)).toEqual(DEFAULT_SLM_SETTINGS);
    expect(parseSlmMeta('{not-json')).toEqual(DEFAULT_SLM_SETTINGS);
    expect(parseSlmMeta('{"targetPct": 500, "reportingDays": 99}')).toEqual(DEFAULT_SLM_SETTINGS);
  });

  it('merges SLM settings without dropping custom JSON keys', () => {
    const start = JSON.stringify({ customersPath: '/api/v2/customers', targetPct: 70 });
    const merged = mergeSlmMeta(start, { reportingDays: 14, readLicences: true });
    const parsed = JSON.parse(merged) as Record<string, unknown>;
    expect(parsed.customersPath).toBe('/api/v2/customers');
    expect(parsed.targetPct).toBe(70);
    expect(parsed.reportingDays).toBe(14);
    expect(parsed.readLicences).toBe(true);
    expect(parseSlmMeta(merged)).toEqual({ targetPct: 70, reportingDays: 14, readLicences: true });
  });

  it('lists the six step-by-step test checks matching the API adapter', () => {
    expect(SLM_TEST_STEPS).toEqual([
      'Sign in',
      'Customers',
      'Devices and scans',
      'Users',
      'Applications',
      'Licences',
    ]);
  });
});
