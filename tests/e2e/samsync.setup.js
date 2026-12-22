import { email, expect, password, test } from './fixtures.js';

test.use({ signedOut: true });

test('SAMSync sign-in works', async ({ page, watch }) => {
  await page.goto('/');
  await page.getByLabel('Work Email').fill(email);
  await page.locator('#login-password').fill(password());
  await page.getByRole('button', { name: 'Sign In', exact: true }).click();
  await expect(page.getByRole('heading', { level: 1, name: /CI/ })).toBeVisible();
  await watch();
  await page.context().storageState({ path: '.auth/samsync.json' });
});
