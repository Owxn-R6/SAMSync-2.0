import { expect, test } from './fixtures.js';
import { expectAccessible, themes, useTheme } from './a11y.js';

const h1 = (page) => page.getByRole('heading', { level: 1 });

for (const theme of themes) {
  test.describe(`${theme} theme`, () => {
    test.beforeEach(({ page }) => useTheme(page, theme));

    for (const path of ['/', '/users', '/api-clients', '/automation', '/scheduled-jobs', '/pages', '/document-studio', '/connections', '/import', '/settings', '/database', '/audit', '/docs']) {
      test(`${path} has no serious accessibility problems`, async ({ page, watch }) => {
        await page.goto(path);
        await expect(h1(page)).toBeVisible();
        await watch();
        await expectAccessible(page);
      });
    }

    test('the add user dialog has no serious accessibility problems and gives focus back', async ({ page, watch }) => {
      await page.goto('/users');
      await watch();
      const open = page.getByRole('button', { name: 'Add Staff User' });
      await open.click();
      const dialog = page.getByRole('dialog', { name: 'Add Staff User' });
      await expect(dialog).toBeVisible();
      await expect(dialog.getByLabel('Full name')).toBeFocused();
      await expectAccessible(page, '.modal');
      await page.keyboard.press('Escape');
      await expect(dialog).toHaveCount(0);
      await expect(open).toBeFocused();
    });
  });
}

test('the skip link and page title work', async ({ page, watch }) => {
  await page.goto('/users');
  await expect(h1(page)).toBeVisible();
  await expect(page).toHaveTitle(/^Users & Access/);
  await page.keyboard.press('Tab');
  const skip = page.getByRole('link', { name: 'Skip to content' });
  await expect(skip).toBeFocused();
  await skip.press('Enter');
  await expect(page.locator('#main-content')).toBeFocused();
  await page.getByRole('link', { name: 'Settings', exact: true }).click();
  await expect(page).toHaveTitle(/^Settings/);
  await watch();
});
