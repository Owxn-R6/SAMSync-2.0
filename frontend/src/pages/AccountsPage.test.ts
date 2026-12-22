import { describe, expect, it, vi } from 'vitest';
import { SupportCase } from '../types';

vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({}) }));
const { openCaseCounts } = await import('../data/openCaseCounts');

const c = (accountId: string, isActive: boolean, isVendorCase = false) => ({ accountId, isActive, isVendorCase }) as SupportCase;

describe('openCaseCounts', () => {
  it('counts active cases per account, leaving out closed, vendor and unmapped cases', () => {
    const counts = openCaseCounts([c('a1', true), c('a1', true), c('a1', false), c('a1', true, true), c('a2', true), c('', true)]);
    expect(counts.get('a1')).toBe(2);
    expect(counts.get('a2')).toBe(1);
    expect(counts.has('')).toBe(false);
  });
});
