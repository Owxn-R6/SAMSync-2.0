// Issue #441: shapes returned by GET /api/database and the pure helpers the explorer page uses.
export interface DbColumn {
  name: string;
  type: string;
  nullable: boolean;
  default: string | null;
  hidden: boolean;
}
export interface DbForeignKey {
  name: string;
  columns: string[];
  refSchema: string;
  refTable: string;
  refColumns: string[];
}
export interface DbTable {
  schema: string;
  name: string;
  comment: string | null;
  approxRows: number;
  bytes: number;
  owner: string;
  columns: DbColumn[];
  primaryKey: string[];
  foreignKeys: DbForeignKey[];
  indexes: { name: string; definition: string; unique: boolean }[];
  grants: { role: string; privileges: string[] }[];
}
export interface DbStructure {
  db: 'live' | 'demo';
  demoConfigured: boolean;
  /** Issue #37: the role the explorer's connection signs in as; while it's an admin, grants aren't enforced. */
  connectedAs: { role: string; admin: boolean };
  tables: DbTable[];
}
export interface DbPreview {
  schema: string;
  table: string;
  columns: string[];
  hiddenColumns: string[];
  rows: (string | null)[][];
}

export const tableKey = (t: { schema: string; name: string }) => `${t.schema}.${t.name}`;

/** shared.* is read and written by several apps; every other schema belongs to one app. */
export const isShared = (schema: string) => schema === 'shared';

export interface Link {
  table: string;
  fk: DbForeignKey;
}

/** What a table points at (its foreign keys) and what points at it (other tables' foreign keys). */
export function linksOf(tables: DbTable[], t: DbTable): { outgoing: Link[]; incoming: Link[] } {
  const key = tableKey(t);
  return {
    outgoing: t.foreignKeys.map((fk) => ({ table: `${fk.refSchema}.${fk.refTable}`, fk })),
    incoming: tables.flatMap((o) =>
      o.foreignKeys.filter((fk) => `${fk.refSchema}.${fk.refTable}` === key).map((fk) => ({ table: tableKey(o), fk }))
    ),
  };
}

/** Matches the table name, schema or any column name. */
export function matchesSearch(t: DbTable, search: string): boolean {
  const q = search.trim().toLowerCase();
  return !q || tableKey(t).toLowerCase().includes(q) || t.columns.some((c) => c.name.toLowerCase().includes(q));
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const units = ['kB', 'MB', 'GB', 'TB'];
  let value = bytes / 1024;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(value < 10 ? 1 : 0)} ${units[unit]}`;
}
