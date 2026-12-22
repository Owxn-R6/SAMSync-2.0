import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import type { Plugin } from 'vite';

const dbDir = fileURLToPath(new URL('../db/', import.meta.url));

/** The first paragraph of the script's opening `--` comment, without the rules and file name line. */
export function headerSummary(sql: string): string {
  const words: string[] = [];
  for (const line of sql.replace(/^\uFEFF/, '').split(/\r?\n/)) {
    if (!line.startsWith('--')) break;
    const text = line.slice(2).trim().replace(/^\d{3}_\w+\.sql\s*/, '');
    if (text && !/^=+$/.test(text)) words.push(text);
    else if (words.length) break;
  }
  return words.join(' ');
}

/** `virtual:db-scripts`: each db/*.sql file and its summary. Only those go in the bundle, not the SQL. */
export function dbScripts(): Plugin {
  return {
    name: 'db-scripts',
    resolveId: (id) => (id === 'virtual:db-scripts' ? '\0db-scripts' : undefined),
    load(id) {
      if (id !== '\0db-scripts') return undefined;
      const scripts = readdirSync(dbDir)
        .filter((name) => name.endsWith('.sql'))
        .sort()
        .map((name) => {
          this.addWatchFile(dbDir + name);
          return { file: `db/${name}`, summary: headerSummary(readFileSync(dbDir + name, 'utf8')) };
        });
      return `export default ${JSON.stringify(scripts)};`;
    },
  };
}
