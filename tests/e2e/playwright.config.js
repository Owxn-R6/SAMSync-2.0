import { defineConfig } from '@playwright/test';
import { randomBytes } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { admin, database, samsync } from './settings.mjs';

const root = fileURLToPath(new URL('../..', import.meta.url));

// The APIs are started from their built DLLs, the web apps from their built pages (vite preview proxies /api like dev does).
// Build first: see README.md.
// Signs the sign-in cookies for this run only
const signingKey = randomBytes(32).toString('base64');
const api = (project, dll, port) => ({
  command: `dotnet bin/Release/net10.0/${dll}.dll --urls http://localhost:${port}`,
  cwd: `${root}/backend/${project}`,
  url: `http://localhost:${port}/api/health`,
  // So a server error shows in the test output
  stdout: 'pipe',
  env: {
    ASPNETCORE_ENVIRONMENT: 'Development',
    ConnectionStrings__Default: database.dotnet,
    AUTH_SIGNING_KEY: signingKey,
    Logging__LogLevel__Default: 'Warning',
    'Logging__LogLevel__Microsoft.AspNetCore': 'Warning',
  },
});
const web = (folder, url) => ({
  command: `node node_modules/vite/bin/vite.js preview --port ${new URL(url).port} --strictPort`,
  cwd: `${root}/${folder}`,
  url,
});

export default defineConfig({
  testDir: '.',
  timeout: 30_000,
  forbidOnly: !!process.env.CI,
  workers: 2,
  reporter: [['list']],
  // No trace: recording one runs a script inside Document Studio's sandboxed preview, which logs a console error
  // Less movement, so a page or box on its way out is never found alongside the new one
  use: { screenshot: 'only-on-failure', contextOptions: { reducedMotion: 'reduce' } },
  webServer: [
    api('SamSync.Api', 'SamSync.Api', 5000),
    api('Admin.Api', 'Admin.Api', 5055),
    web('frontend', samsync),
    web('admin-frontend', admin),
  ],
  projects: [
    { name: 'samsync-sign-in', testMatch: 'samsync.setup.js', use: { baseURL: samsync } },
    { name: 'admin-sign-in', testMatch: 'admin.setup.js', use: { baseURL: admin } },
    { name: 'samsync', testMatch: ['samsync.spec.js', 'samsync.a11y.js'], dependencies: ['samsync-sign-in'], use: { baseURL: samsync, storageState: '.auth/samsync.json' } },
    { name: 'admin', testMatch: ['admin.spec.js', 'admin.a11y.js'], dependencies: ['admin-sign-in'], use: { baseURL: admin, storageState: '.auth/admin.json' } },
  ],
});
