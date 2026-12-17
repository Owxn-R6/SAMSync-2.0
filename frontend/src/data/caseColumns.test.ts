import { describe, expect, it } from 'vitest';
import { SupportCase } from '../types';
import { findVendorCase } from './caseColumns';

const c = (id: string, caseNumber: string, isVendorCase: boolean) => ({ id, caseNumber, isVendorCase }) as SupportCase;

describe('findVendorCase', () => {
  const cases = [c('sn', '05137938', false), c('flex', '05137938', true), c('other', '05140127', true)];

  it('finds the vendor case with that number, never a non-vendor case', () => {
    expect(findVendorCase(cases, '05137938')?.id).toBe('flex');
  });

  it('finds nothing for an unknown or empty reference', () => {
    expect(findVendorCase(cases, '99999999')).toBeUndefined();
    expect(findVendorCase(cases, '')).toBeUndefined();
  });
});
