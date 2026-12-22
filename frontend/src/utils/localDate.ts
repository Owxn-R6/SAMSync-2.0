/**
 * The date on the user's clock as YYYY-MM-DD. Don't use toISOString() for this: it gives the UTC date, which in
 * the UK is still yesterday between midnight and 1am during British Summer Time.
 */
export function localDate(d: Date = new Date()): string {
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${d.getFullYear()}-${m}-${day}`;
}
