export type Mapping = Record<string, string>;

export interface ImportType {
  key: string;
  label: string;
  fields: { key: string; label: string; help?: string | null }[];
}

export interface RowResult {
  row: number;
  action: 'create' | 'update' | 'skip' | 'error';
  key: string;
  errors: string[];
  changes: Record<string, { from: string | null; to: string | null }>;
}

/** A saved mapping, kept to the columns this file has. */
export function mappingForHeaders(saved: Mapping, headers: string[]): Mapping {
  return Object.fromEntries(Object.entries(saved).filter(([header]) => headers.includes(header)));
}

/** Columns in the file that no field takes, so the page can say they are left out. */
export function unmappedColumns(headers: string[], mapping: Mapping): string[] {
  return headers.filter((h) => h.trim() && !mapping[h]);
}

/** "field: old → new" for each change; every value is shown as text, never as HTML. */
export function describeChanges(changes: RowResult['changes'], fields: ImportType['fields']): string {
  return Object.entries(changes)
    .filter(([key]) => fields.some((f) => f.key === key))
    .map(([key, c]) => `${fields.find((f) => f.key === key)!.label}: ${c.from ?? '(empty)'} → ${c.to ?? '(empty)'}`)
    .join('; ');
}
