import { test as base, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { email, passwordFile } from './settings.mjs';

export { email, expect };
export const password = () => readFileSync(passwordFile, 'utf8');

// Every test fails on a console error, a page crash or an /api call that fails, whatever else it checks.
export const test = base.extend({
  // Before sign-in the apps ask who you are and are told 401. The sign-in setups allow exactly that.
  signedOut: [false, { option: true }],
  watch: [
    async ({ page, signedOut }, use) => {
      const problems = [];
      const pending = new Set();
      const isApi = (r) => new URL(r.url()).pathname.startsWith('/api/');
      const expected = (url, status) => signedOut && status === 401 && new URL(url).pathname === '/api/auth/me';

      page.on('console', (m) => {
        // A failed request also logs "Failed to load resource"; the response handler reports it better
        if (m.type() === 'error' && !m.text().startsWith('Failed to load resource')) problems.push(`console: ${m.text()}`);
      });
      page.on('pageerror', (e) => problems.push(`page error: ${e.message}`));
      page.on('request', (r) => {
        if (isApi(r) && r.resourceType() !== 'eventsource') pending.add(r);
      });
      page.on('requestfinished', (r) => pending.delete(r));
      page.on('requestfailed', (r) => {
        pending.delete(r);
        // Leaving a page cancels what it was still asking for
        const why = r.failure()?.errorText ?? '';
        if (isApi(r) && !why.includes('ERR_ABORTED')) problems.push(`${r.method()} ${r.url()} failed: ${why}`);
      });
      page.on('response', (r) => {
        if (isApi(r.request()) && r.status() >= 400 && !expected(r.url(), r.status()))
          problems.push(`${r.status()} ${r.request().method()} ${r.url()}`);
      });

      // Waits until the page has had every answer it asked for, then reports anything that went wrong
      const settled = async () => {
        await expect.poll(() => [...pending].map((r) => r.url()), { message: 'API calls still waiting' }).toEqual([]);
        expect(problems).toEqual([]);
      };
      await use(settled);
      expect(problems).toEqual([]);
    },
    { auto: true },
  ],
});
