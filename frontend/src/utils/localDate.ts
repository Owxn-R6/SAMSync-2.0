/**
 * The date on the user's clock as YYYY-MM-DD. Don't use toISOString() for this: it gives the UTC date, which in
 * the UK is still yesterday between midnight and 1am during British Summer Time.
 */
export function localDate(d: Date = new Date()): string {
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${d.getFullYear()}-${m}-${day}`;
}

// Display only: <input type="date">, API payloads, CSV exports and sort keys keep the ISO value.
const ISO = /^(\d{4}-\d{2}-\d{2})(?:[T ](\d\d:\d\d(?::\d\d(?:\.\d+)?)?)(Z|[+-]\d\d:?\d\d)?)?$/;

function show(value: string | number | null | undefined, withTime: boolean): string {
  if (value === null || value === undefined || value === '') return '—';
  let d: Date;
  let timeZone = 'Europe/London';
  if (typeof value === 'number') d = new Date(value);
  else {
    const m = ISO.exec(value);
    if (!m) return '—';
    if (!m[2]) withTime = false;
    // No zone on the text: it already is the date (and time) to show, so read and print it in the same zone.
    if (!m[3]) timeZone = 'UTC';
    d = new Date(m[3] ? value.replace(' ', 'T') : `${m[1]}T${m[2] ?? '00:00'}Z`);
  }
  if (Number.isNaN(d.getTime())) return '—';
  return d.toLocaleString('en-GB', {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    ...(withTime ? { hour: '2-digit', minute: '2-digit' } : {}),
    timeZone,
  });
}

/** "3 Dec 2026" (UK time), or "—" for nothing or not a date. */
export const formatDate = (value: string | number | null | undefined): string => show(value, false);

/** "3 Dec 2026, 14:05" (UK time); a date with no time shows as the date only. */
export const formatDateTime = (value: string | number | null | undefined): string => show(value, true);
