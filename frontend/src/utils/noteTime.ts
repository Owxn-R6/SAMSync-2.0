/**
 * A time with a zone (from the server) as local yyyy-MM-dd HH:mm.
 * Anything else (demo data, older cached notes) is already plain text and is shown as it is.
 */
export function formatNoteTime(value: string): string {
  if (!/T.+(Z|[+-]\d\d:\d\d)$/.test(value)) return value;
  const d = new Date(value);
  const two = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())} ${two(d.getHours())}:${two(d.getMinutes())}`;
}
