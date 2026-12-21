import { describe, expect, it } from 'vitest';
import { escapeCsvCell } from './csv';

describe('escapeCsvCell', () => {
  it('quotes cells and stops spreadsheet formulas', () => {
    expect(escapeCsvCell('Contoso "UK"')).toBe('"Contoso ""UK"""');
    expect(escapeCsvCell('=HYPERLINK("x")')).toBe('"\'=HYPERLINK(""x"")"');
    expect(escapeCsvCell('@SUM(A1)')).toBe('"\'@SUM(A1)"');
    expect(escapeCsvCell(-5)).toBe('"-5"');
  });
});
