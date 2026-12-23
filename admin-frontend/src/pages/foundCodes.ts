export const FIELDS = ['category', 'subcategory', 'state', 'priority'] as const;

export interface ServiceNowCode {
  field: string;
  label: string;
  code: string;
}

export interface FoundCodes {
  mappings: ServiceNowCode[];
  // Labels ServiceNow uses more than one code for: left for a person
  unclear: string[];
  cases: number;
}

/** The codes found in ServiceNow that the table has no row for. A row already there is never changed. */
export function missingCodes(rows: ServiceNowCode[], found: ServiceNowCode[]): ServiceNowCode[] {
  const key = (c: ServiceNowCode) => `${c.field}|${c.label.trim().toLowerCase()}`;
  const have = new Set(rows.map(key));
  return found.filter((c) => !have.has(key(c)));
}

export function foundMessage(added: number, found: FoundCodes): string {
  const unclear = found.unclear.length ? ` Left out because ServiceNow has more than one code for it: ${found.unclear.join(', ')}.` : '';
  if (found.cases === 0) return "No ServiceNow cases have been brought in yet, so there's nothing to find codes in.";
  if (added === 0) return `Nothing to add: every code found is already here.${unclear}`;
  return `Added ${added} ${added === 1 ? 'code' : 'codes'} from ServiceNow. Check them, then press Save codes to keep them.${unclear}`;
}
