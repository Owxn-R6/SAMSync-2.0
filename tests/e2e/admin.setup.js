import { email, expect, password, test } from './fixtures.js';

test.use({ signedOut: true });

test('Admin console sign-in works', async ({ page, watch }) => {
  await page.goto('/');
  await page.getByLabel('Work email').fill(email);
  await page.getByLabel('Password').fill(password());
  await page.getByRole('button', { name: 'Sign in to Admin Console' }).click();
  await expect(page.getByRole('link', { name: 'Connections', exact: true })).toBeVisible();
  await watch();
  await page.context().storageState({ path: '.auth/admin.json' });
});
