import { describe, expect, it } from 'vitest';
import { SupportCase } from '../types';
import {
  caseCategory,
  caseListColumns,
  casePriorityRank,
  casePriorityTone,
  caseRaisedVia,
  findVendorCase,
  linkedCases,
  vendorRefParts,
  vendorRefsIn,
} from './caseColumns';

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

describe('vendorRefsIn', () => {
  it('finds every reference, however the second one was added (real examples)', () => {
    expect(vendorRefsIn('03004995 / 03041804')).toEqual(['03004995', '03041804']);
    expect(vendorRefsIn('05032140/05037927')).toEqual(['05032140', '05037927']);
    expect(vendorRefsIn('04337124/ New one- 04970041')).toEqual(['04337124', '04970041']);
    expect(vendorRefsIn('04797663 - NEW 02971515')).toEqual(['04797663', '02971515']);
    expect(vendorRefsIn('03050610 Same as NBS issue SCCS0024413')).toEqual(['03050610', 'SCCS0024413']);
    expect(vendorRefsIn('05137938, 05137938')).toEqual(['05137938']);
  });

  it('finds nothing in an empty field or plain text', () => {
    expect(vendorRefsIn('')).toEqual([]);
    expect(vendorRefsIn(undefined)).toEqual([]);
    expect(vendorRefsIn('Raised by phone')).toEqual([]);
  });
});

describe('vendorRefParts', () => {
  it('keeps the text around the references', () => {
    expect(vendorRefParts('04337124/ New one- 04970041')).toEqual([
      { text: '04337124', isRef: true },
      { text: '/ New one- ', isRef: false },
      { text: '04970041', isRef: true },
    ]);
  });
});

describe('caseCategory', () => {
  it('shows the category and subcategory together, or nothing', () => {
    expect(
      caseCategory({
        category: 'User access',
        subcategory: 'SSO or certificate',
      } as SupportCase)
    ).toBe('User access > SSO or certificate');
    expect(caseCategory({ category: '', subcategory: '' } as SupportCase)).toBe('');
  });
});

describe('casePriorityRank', () => {
  it('reads SAMSync and ServiceNow priority labels', () => {
    expect(casePriorityRank('P1')).toBe(1);
    expect(casePriorityRank('1 - Critical')).toBe(1);
    expect(casePriorityRank('2 - High')).toBe(2);
    expect(casePriorityRank('p3')).toBe(3);
    expect(casePriorityRank('Low')).toBe(4);
    expect(casePriorityRank('12')).toBe(9);
    expect(casePriorityRank('')).toBe(9);
    expect(casePriorityRank(undefined)).toBe(9);
  });

  it('colours 1 red, 2 amber and the rest grey', () => {
    expect(casePriorityTone('1 - Critical')).toBe('red');
    expect(casePriorityTone('P2')).toBe('amber');
    expect(casePriorityTone('4 - Low')).toBe('gray');
  });
});

describe('caseListColumns', () => {
  it('has a Category header, so the Cases page cells line up with their headers', () => {
    expect(caseListColumns.map((col) => col.label)).toContain('Category');
  });
});

describe('caseRaisedVia (#439)', () => {
  const rv = (raisedVia: string | undefined, isVendorCase = false) => caseRaisedVia({ raisedVia, isVendorCase } as SupportCase);

  it('labels each origin, and a vendor case is always Vendor', () => {
    expect(rv('ServiceNowCustomer')).toBe('ServiceNow: customer');
    expect(rv('ServiceNowTeam')).toBe('ServiceNow: our team');
    expect(rv('ORBIT')).toBe('ORBIT');
    expect(rv('SAMSync')).toBe('Sync'); // saved as SAMSync, read as Sync
    expect(rv('SAMSync', true)).toBe('Vendor');
  });

  it('says Unknown rather than guess, also for an older API with no value', () => {
    expect(rv('Unknown')).toBe('Unknown');
    expect(rv(undefined)).toBe('Unknown');
  });
});

describe('linkedCases (#484)', () => {
  const flex = { ...c('flex', '05137938', true), customerReference: '' };
  const flex2 = { ...c('flex2', '05140127', true), customerReference: 'for CS0099999' };
  const sn = { ...c('sn', 'CS0012345', false), customerReference: '05137938 / NEW 05140127' };
  const other = { ...c('other', 'CS0099999', false), linkedCaseIds: ['flex'] };
  const lone = c('lone', 'CS0000001', false);
  const flexLinked = { ...flex, linkedCaseIds: ['other'] };
  const all = [flexLinked, flex2, sn, other, lone];
  const ids = (x: SupportCase) => linkedCases(x, all).map((l) => [l.linked.id, l.manual]);

  it('finds a customer case\'s vendor cases from its reference and by hand', () => {
    expect(ids(sn)).toEqual([['flex', false], ['flex2', false]]);
    expect(ids(other)).toEqual([['flex', true], ['flex2', false]]);
    expect(ids(lone)).toEqual([]);
  });

  it('finds a vendor case\'s customer cases the other way round, never other vendor cases', () => {
    expect(ids(flexLinked)).toEqual([['sn', false], ['other', true]]);
    // Its own reference gives a ServiceNow case number
    expect(ids(flex2)).toEqual([['sn', false], ['other', false]]);
  });
});
