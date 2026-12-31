// A throwaway Sync + ORBIT on this machine, in DEMO mode: two new databases, both demo seeds, one made-up Consultant (no Admin menu).
import { spawn } from 'node:child_process';
import { pbkdf2Sync, randomBytes } from 'node:crypto';
import { readdirSync, readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../..', import.meta.url));
// tests/e2e's Playwright and pg: no dependencies of our own
const e2e = createRequire(new URL('../e2e/package.json', import.meta.url));
export const { chromium } = e2e('@playwright/test');
const pg = e2e('pg');

export const sync = 'http://localhost:5173';
export const orbit = 'http://localhost:5380/northstar/index.html';
const email = 'sam.taylor@dev.example';

// Any database on the server: the recorder drops and makes its own two
const server = new URL(process.env.TUTORIAL_DATABASE_URL ?? 'postgres://postgres:ci-only@localhost:5432/postgres');
if (!['localhost', '127.0.0.1'].includes(server.hostname)) throw new Error('TUTORIAL_DATABASE_URL must be on this machine.');
const names = { live: 'sync_tutorial_live', demo: 'sync_tutorial_demo' };
const urlOf = (name) => Object.assign(new URL(server), { pathname: `/${name}` }).href;
const dotnet = (name) =>
  `Host=${server.hostname};Port=${server.port || 5432};Database=${name};Username=${server.username};Password=${decodeURIComponent(server.password)}`;

async function query(url, run) {
  const db = new pg.Client({ connectionString: url });
  await db.connect();
  try { return await run(db); } finally { await db.end(); }
}

async function seed(password) {
  await query(server.href, async (db) => {
    for (const name of Object.values(names)) {
      await db.query(`DROP DATABASE IF EXISTS ${name} WITH (FORCE)`);
      await db.query(`CREATE DATABASE ${name}`);
    }
  });
  const dir = new URL('../../db/', import.meta.url);
  // The same scripts, in the same order, as db/apply-db.ps1
  const schema = readdirSync(dir).filter((f) => /^\d{3}_.*\.sql$/.test(f) && !f.startsWith('014_')).sort();
  const salt = randomBytes(16);
  // The format of backend/SamSyncOrbit.SharedData/Auth/PasswordHashing.cs
  const hash = `pbkdf2-sha256$310000$${salt.toString('base64')}$${pbkdf2Sync(password, salt, 310000, 32, 'sha256').toString('base64')}`;
  for (const [mode, name] of Object.entries(names)) {
    await query(urlOf(name), async (db) => {
      // The made-up customers (003, 007 and both demo seeds) go only into the demo database, as apply-db.ps1 does
      const files = mode === 'demo'
        ? [...schema, 'demo/demo_seed.sql', 'demo/demo_seed_consultancy.sql', 'demo/demo_seed_servers.sql', 'demo/demo_seed_showcase.sql', 'demo/demo_seed_quarterly.sql']
        : schema.filter((f) => !/^00[37]_/.test(f));
      for (const file of files) {
        await db.query(readFileSync(new URL(file, dir), 'utf8').replace(/^\uFEFF/, '')).catch((e) => { throw new Error(`${file}: ${e.message}`); });
      }
      const { rows } = await db.query(
        `INSERT INTO shared.users (id, full_name, email, app_role, team_name) VALUES (md5('tutorial-sam')::uuid, 'Sam Taylor', $1, 'Consultant', 'SAM Technical') RETURNING id`,
        [email]);
      if (mode === 'demo') await db.query(readFileSync(new URL('sam.sql', import.meta.url), 'utf8'));
      if (mode === 'live')
        await db.query('INSERT INTO shared.local_credentials (user_id, password_hash, must_change_password) VALUES ($1, $2, false)', [rows[0].id, hash]);
    });
  }
}

const children = [];
const LOG = process.env.TUTORIAL_APP_LOG;
function start(command, args, cwd, env) {
  const child = spawn(command, args, { cwd: `${root}/${cwd}`, env: { ...process.env, ...env }, stdio: ['ignore', 'pipe', 'pipe'] });
  let log = '';
  for (const s of [child.stdout, child.stderr]) s.on('data', (d) => { log = (log + d).slice(-4000); if (LOG) process.stderr.write(d); });
  child.on('exit', (code) => { if (code) console.error(`${command} ${args[0]} stopped (${code}):\n${log}`); });
  children.push(child);
}
export const stop = () => children.splice(0).forEach((c) => c.kill());

async function up(url) {
  for (let i = 0; i < 120; i++) {
    if (await fetch(url).then((r) => r.ok, () => false)) return;
    await new Promise((f) => setTimeout(f, 500));
  }
  throw new Error(`Nothing answered at ${url}`);
}

// Returns the signed-in cookie, which both apps accept
export async function startStack() {
  for (const url of [`${sync}/`, 'http://localhost:5000/api/health', orbit])
    if (await fetch(url).then(() => true, () => false)) throw new Error(`Something is already running at ${url}. Stop it first.`);
  const password = `Tu!7-${randomBytes(18).toString('base64url')}`;
  await seed(password);
  const env = {
    ASPNETCORE_ENVIRONMENT: 'Development',
    ConnectionStrings__Default: dotnet(names.live),
    ConnectionStrings__Demo: dotnet(names.demo),
    AUTH_SIGNING_KEY: randomBytes(32).toString('base64'),
    Logging__LogLevel__Default: 'Warning',
    'Logging__LogLevel__Microsoft.AspNetCore': 'Warning',
    // So the logo menus offer the other app. record.mjs sends these addresses to the local ones. No admin console: it is never shown
    ORBIT_SITE_URL: 'https://orbit.example/northstar/index.html',
    ORBIT_SIGNIN: 'samsync',
    ORBIT_SAMSYNC_SITE: 'https://sync.example',
  };
  // The admin console's API puts the document templates in both databases when it starts, as on a real system. Then it is stopped
  start('dotnet', ['bin/Release/net11.0/Admin.Api.dll', '--urls', 'http://localhost:5100'], 'backend/Admin.Api', env);
  await query(urlOf(names.demo), async (db) => {
    for (let i = 0; i < 100; i++) {
      if ((await db.query('SELECT 1 FROM shared.document_templates LIMIT 1')).rowCount) return;
      await new Promise((f) => setTimeout(f, 500));
    }
    throw new Error('The document templates were never added.');
  });
  children.pop().kill();
  start('dotnet', ['bin/Release/net11.0/SamSync.Api.dll', '--urls', 'http://localhost:5000'], 'backend/SamSync.Api', env);
  await up('http://localhost:5000/api/health');
  start(process.execPath, ['node_modules/vite/bin/vite.js', 'preview', '--port', '5173', '--strictPort'], 'frontend', {});
  await up(`${sync}/`);
  // The demo customers' made-up Snow Atlas readings and server check-ins (issue #561), from the automation engine as on a real demo
  start('dotnet', ['bin/Release/net11.0/SamSync.Automation.dll', '--urls', 'http://localhost:5066'], 'backend/SamSync.Automation', env);
  await up('http://localhost:5066/health');
  const fed = await fetch('http://localhost:5066/api/connectors/poll-due', { method: 'POST' });
  if (!fed.ok) throw new Error(`The demo feed failed: ${fed.status} ${await fed.text()}`);
  // It stays running: the made-up servers count as silent 15 minutes after their last check-in
  setInterval(() => fetch('http://localhost:5066/api/connectors/poll-due', { method: 'POST' }).catch(() => {}), 5 * 60000).unref();
  // ORBIT reads Sync when it starts and then every 5 minutes, so it starts after the seed
  start('dotnet', ['Orbit.Web.dll'], 'orbit/src/Orbit.Web/bin/Release/net11.0', { ...env, PORT: '5380' });
  await up(orbit);
  // ORBIT scores the readings two minutes after it starts
  console.log('Waiting for ORBIT to score the demo customers (about 2 minutes)...');
  await query(urlOf(names.demo), async (db) => {
    for (let i = 0; i < 100; i++) {
      if ((await db.query('SELECT 1 FROM orbit.account_score_history LIMIT 1')).rowCount) return;
      await new Promise((f) => setTimeout(f, 2000));
    }
    throw new Error('ORBIT never scored the demo customers.');
  });

  const signIn = await fetch(`${sync}/api/auth/login`, {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'SamSync' }, body: JSON.stringify({ email, password }),
  });
  if (!signIn.ok) throw new Error(`Sign-in failed: ${signIn.status} ${await signIn.text()}`);
  const cookies = signIn.headers.getSetCookie().map((line) => {
    const [pair] = line.split(';');
    const at = pair.indexOf('=');
    return { name: pair.slice(0, at), value: pair.slice(at + 1), domain: 'localhost', path: '/' };
  });
  return { cookies, origins: [] };
}

// Stops what this run started, then the two databases go too
export async function dropStack() {
  stop();
  await query(server.href, async (db) => { for (const name of Object.values(names)) await db.query(`DROP DATABASE IF EXISTS ${name} WITH (FORCE)`); });
}
