// Sorting for the Reporting table. Every column can be sorted.
// Empty cells ('—' or blank) always go to the bottom, whichever way the column is sorted.

export interface ReportingSortRow {
  accountName: string;
  productNames: string;
  startDate: string;
  endDate: string;
  billingSchedule: string;
  dealLength: string;
  licenseCount: number;
  expired: boolean;
}

export type ReportingSortKey =
  | 'accountName'
  | 'productNames'
  | 'startDate'
  | 'endDate'
  | 'billingSchedule'
  | 'dealLength'
  | 'licenseCount'
  | 'status';

export type SortDirection = 'asc' | 'desc';

const isEmpty = (value: string) => value.trim() === '' || value.trim() === '—';

function sortValue(row: ReportingSortRow, key: ReportingSortKey): string | number {
  if (key === 'licenseCount') return row.licenseCount;
  if (key === 'status') return row.expired ? 'Expired' : 'Active';
  return row[key];
}

export function compareReportingRows(
  a: ReportingSortRow,
  b: ReportingSortRow,
  key: ReportingSortKey,
  dir: SortDirection
): number {
  const valA = sortValue(a, key);
  const valB = sortValue(b, key);
  const flip = dir === 'asc' ? 1 : -1;

  if (typeof valA === 'number' && typeof valB === 'number') {
    return (valA - valB) * flip;
  }

  const strA = String(valA);
  const strB = String(valB);
  const emptyA = isEmpty(strA);
  const emptyB = isEmpty(strB);
  if (emptyA || emptyB) {
    if (emptyA && emptyB) return 0;
    return emptyA ? 1 : -1;
  }
  // numeric: true puts "2 Year" before "10 Year"; ISO dates sort correctly as text.
  return strA.localeCompare(strB, undefined, { numeric: true, sensitivity: 'base' }) * flip;
}
