// Fills an EMPTY throwaway database with the schema, the made-up demo data and one CI-only Admin with a random password.
// The password is kept in .auth/, never committed.
import { pbkdf2Sync, randomBytes } from 'node:crypto';
import { mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import pg from 'pg';
import { database, email, passwordFile } from './settings.mjs';

const url = new URL(database.url);
// It writes a known Admin account, so it must never reach a real database.
if (!['localhost', '127.0.0.1'].includes(url.hostname) || !database.name.includes('demo'))
  throw new Error('E2E_DATABASE_URL must be a demo database on this machine.');

const db = new pg.Client({ connectionString: database.url });
await db.connect();
const dir = new URL('../../db/', import.meta.url);
// The same scripts, in the same order, as db/apply-db.ps1 -Demo
const scripts = readdirSync(dir).filter((f) => /^\d{3}_.*\.sql$/.test(f) && !f.startsWith('014_')).sort();
for (const file of [...scripts, 'demo/demo_seed.sql', 'demo/demo_seed_consultancy.sql', 'demo/demo_seed_servers.sql', 'demo/demo_seed_showcase.sql', 'demo/demo_seed_quarterly.sql']) {
  await db.query(readFileSync(new URL(file, dir), 'utf8').replace(/^\uFEFF/, '')).catch((e) => {
    throw new Error(`${file}: ${e.message}`);
  });
}

// The format of backend/SamSyncOrbit.SharedData/Auth/PasswordHashing.cs
const password = `Ci!7-${randomBytes(18).toString('base64url')}`;
const salt = randomBytes(16);
const hash = `pbkdf2-sha256$310000$${salt.toString('base64')}$${pbkdf2Sync(password, salt, 310000, 32, 'sha256').toString('base64')}`;
// db/171 sets demo the first time. This one database is what the tests read, so it is unlocked.
await db.query("UPDATE shared.app_settings SET value = 'live' WHERE key = 'data_mode'");

const { rows } = await db.query(
  `INSERT INTO shared.users (full_name, email, app_role, team_name) VALUES ('CI Browser Test', $1, 'Admin', 'CI')
   ON CONFLICT (email) DO UPDATE SET app_role = 'Admin' RETURNING id`,
  [email],
);
await db.query(
  `INSERT INTO shared.local_credentials (user_id, password_hash, must_change_password) VALUES ($1, $2, false)
   ON CONFLICT (user_id) DO UPDATE SET password_hash = excluded.password_hash, failed_attempts = 0, locked_until = NULL`,
  [rows[0].id, hash],
);
await db.end();
mkdirSync(new URL('.auth/', import.meta.url), { recursive: true });
writeFileSync(passwordFile, password);
console.log(`Database ready: ${scripts.length} scripts, demo data and ${email}.`);
