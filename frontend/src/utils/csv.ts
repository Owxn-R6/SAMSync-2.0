export function escapeCsvCell(value: string | number | boolean): string {
  const text = String(value);
  // A leading = + - @ makes Excel run the cell as a formula; synced names are not trusted.
  const safe = typeof value === 'string' && /^[=+\-@\t\r]/.test(text) ? `'${text}` : text;
  return `"${safe.replace(/"/g, '""')}"`;
}
