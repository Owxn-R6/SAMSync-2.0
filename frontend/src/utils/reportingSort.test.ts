import { describe, expect, it } from 'vitest';
import { compareReportingRows, ReportingSortKey, ReportingSortRow } from './reportingSort';

const row = (overrides: Partial<ReportingSortRow>): ReportingSortRow => ({
  accountName: 'Account',
  productNames: 'Product',
  startDate: '2026-01-01',
  endDate: '2027-01-01',
  billingSchedule: 'Annual',
  dealLength: '1 Year',
  licenseCount: 100,
  expired: false,
  ...overrides,
});

const sortBy = (rows: ReportingSortRow[], key: ReportingSortKey, dir: 'asc' | 'desc') =>
  [...rows].sort((a, b) => compareReportingRows(a, b, key, dir));

describe('compareReportingRows', () => {
  it('sorts the columns that could not be sorted before', () => {
    const rows = [
      row({ accountName: 'A', productNames: 'Snow', startDate: '2026-05-01', billingSchedule: 'Quarterly' }),
      row({ accountName: 'B', productNames: 'Flexera', startDate: '2025-02-01', billingSchedule: 'Annual' }),
    ];
    expect(sortBy(rows, 'productNames', 'asc').map((r) => r.accountName)).toEqual(['B', 'A']);
    expect(sortBy(rows, 'startDate', 'asc').map((r) => r.accountName)).toEqual(['B', 'A']);
    expect(sortBy(rows, 'startDate', 'desc').map((r) => r.accountName)).toEqual(['A', 'B']);
    expect(sortBy(rows, 'billingSchedule', 'asc').map((r) => r.accountName)).toEqual(['B', 'A']);
  });

  it('sorts deal length by number, so 2 Year comes before 10 Year', () => {
    const rows = [row({ accountName: 'Ten', dealLength: '10 Year' }), row({ accountName: 'Two', dealLength: '2 Year' })];
    expect(sortBy(rows, 'dealLength', 'asc').map((r) => r.accountName)).toEqual(['Two', 'Ten']);
  });

  it('sorts status and license count', () => {
    const rows = [
      row({ accountName: 'Old', expired: true, licenseCount: 5 }),
      row({ accountName: 'New', expired: false, licenseCount: 50 }),
    ];
    expect(sortBy(rows, 'status', 'asc').map((r) => r.accountName)).toEqual(['New', 'Old']);
    expect(sortBy(rows, 'licenseCount', 'desc').map((r) => r.accountName)).toEqual(['New', 'Old']);
  });

  it('keeps empty cells at the bottom in both directions', () => {
    const rows = [row({ accountName: 'None', startDate: '—' }), row({ accountName: 'Z', startDate: '2026-01-01' }), row({ accountName: 'Y', startDate: '2025-01-01' })];
    expect(sortBy(rows, 'startDate', 'asc').map((r) => r.accountName)).toEqual(['Y', 'Z', 'None']);
    expect(sortBy(rows, 'startDate', 'desc').map((r) => r.accountName)).toEqual(['Z', 'Y', 'None']);
  });
});
