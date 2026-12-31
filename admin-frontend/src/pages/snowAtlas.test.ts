import { describe, expect, it } from 'vitest';
import { baseUrlFor, DEMO_BASE_URL, regionFor, testVerdict } from './snowAtlas';

describe('snowAtlas', () => {
  it('builds only region addresses', () => {
    expect(baseUrlFor('uksouth')).toBe('https://uksouth.snowsoftware.io');
    expect(baseUrlFor('demo')).toBe(DEMO_BASE_URL);
  });

  it('turns test steps into a verdict', () => {
    expect(testVerdict([{ name: 'Sign in', permission: null, required: true, state: 'ok', text: '' }], true)).toBe('ok');
    expect(testVerdict([{ name: 'SaaS', permission: 'saas.connectors.r', required: false, state: 'bad', text: '' }], true)).toBe('part');
    expect(testVerdict([], false)).toBe('bad');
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
});
