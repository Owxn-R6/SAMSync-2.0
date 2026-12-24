import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { DatabaseExplorerPage } from './DatabaseExplorerPage';
import { DbTable, formatBytes, linksOf, matchesSearch } from './databaseExplorer';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn() },
}));

const table = (schema: string, name: string, extra: Partial<DbTable> = {}): DbTable => ({
  schema,
  name,
  comment: null,
  approxRows: 10,
  bytes: 8192,
  owner: 'role_migrator',
  columns: [{ name: 'id', type: 'uuid', nullable: false, default: null, hidden: false }],
  primaryKey: ['id'],
  foreignKeys: [],
  indexes: [],
  grants: [],
  ...extra,
});

const accounts = table('shared', 'accounts', { grants: [{ role: 'role_samsync_api', privileges: ['SELECT', 'UPDATE (name)'] }] });
const notes = table('samsync', 'notes', {
  columns: [
    { name: 'id', type: 'uuid', nullable: false, default: null, hidden: false },
    { name: 'account_id', type: 'uuid', nullable: true, default: null, hidden: false },
    { name: 'api_key', type: 'text', nullable: true, default: null, hidden: true },
  ],
  foreignKeys: [{ name: 'fk_notes_account', columns: ['account_id'], refSchema: 'shared', refTable: 'accounts', refColumns: ['id'] }],
});
const tables = [accounts, notes];

describe('database explorer helpers', () => {
  it('finds what a table links to and what links to it', () => {
    expect(linksOf(tables, notes).outgoing.map((l) => l.table)).toEqual(['shared.accounts']);
    expect(linksOf(tables, accounts).incoming.map((l) => l.table)).toEqual(['samsync.notes']);
    expect(linksOf(tables, accounts).outgoing).toEqual([]);
  });

  it('searches table names and column names', () => {
    expect(matchesSearch(notes, 'ACCOUNT_ID')).toBe(true);
    expect(matchesSearch(accounts, 'samsync')).toBe(false);
    expect(matchesSearch(accounts, '  ')).toBe(true);
  });

  it('formats sizes', () => {
    expect(formatBytes(500)).toBe('500 B');
    expect(formatBytes(8192)).toBe('8.0 kB');
    expect(formatBytes(50 * 1024 * 1024)).toBe('50 MB');
  });
});

describe('DatabaseExplorerPage', () => {
  beforeEach(() => {
    vi.mocked(adminApi.get).mockReset();
  });

  const render = async (admin = true) => {
    vi.mocked(adminApi.get).mockImplementation(async (path: string) => {
      if (path.startsWith('/api/database/rows')) {
        return { schema: 'samsync', table: 'notes', columns: ['id', 'account_id'], hiddenColumns: ['api_key'], rows: [['1', null]] } as never;
      }
      return { db: path.includes('demo') ? 'demo' : 'live', demoConfigured: true, connectedAs: { role: admin ? 'pgadmin' : 'role_admin_api', admin }, tables } as never;
    });
    const el = document.createElement('div');
    await act(async () => createRoot(el).render(<DatabaseExplorerPage />));
    const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(text)) as HTMLButtonElement;
    return { el, button };
  };

  it('marks shared tables, drills into linked tables and goes back', async () => {
    const { el, button } = await render();
    expect(el.textContent).toContain('shared by all apps');
    expect(el.textContent).toContain('owned by samsync');

    await act(async () => button('notes').click());
    expect(el.querySelector('h2')?.textContent).toBe('samsync.notes');
    expect(el.textContent).toContain('hidden in preview');

    await act(async () => button('→ shared.accounts').click());
    expect(el.querySelector('h2')?.textContent).toBe('shared.accounts');
    expect(el.textContent).toContain('role_samsync_api: SELECT, UPDATE (name)');
    const linkedFrom = el.querySelector('[aria-label="Open samsync.notes"]') as SVGGElement;
    expect(linkedFrom).not.toBeNull();

    await act(async () => button('Back').click());
    expect(el.querySelector('h2')?.textContent).toBe('samsync.notes');
  });

  it('says grants are only intended while the apps connect as the database admin', async () => {
    const { el, button } = await render();
    await act(async () => button('accounts').click());
    expect(el.textContent).toContain('Intended permissions');
    expect(el.textContent).toContain('Apps currently connect as: pgadmin');
    expect(el.textContent).toContain("aren't enforced yet; see issue #37");
  });

  it('drops the not-enforced notice once the connection is not an admin role', async () => {
    const { el, button } = await render(false);
    await act(async () => button('accounts').click());
    expect(el.textContent).toContain('Apps currently connect as: role_admin_api');
    expect(el.textContent).not.toContain('enforced yet');
  });

  it('previews rows from the chosen database and says what was hidden', async () => {
    const { el, button } = await render();
    await act(async () => button('Demo').click());
    expect(adminApi.get).toHaveBeenLastCalledWith('/api/database?db=demo');

    await act(async () => button('notes').click());
    await act(async () => button('Preview first 25 rows').click());
    expect(adminApi.get).toHaveBeenLastCalledWith('/api/database/rows?db=demo&schema=samsync&table=notes');
    expect(el.textContent).toContain('Hidden: api_key');
    expect(el.textContent).toContain('null');
  });
});
