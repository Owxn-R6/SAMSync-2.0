import { expect, test } from './fixtures.js';
import { expectAccessible, expectNoSidewaysScroll, themes, useTheme } from './a11y.js';

const h1 = (page) => page.getByRole('heading', { level: 1 });

for (const theme of themes) {
  test.describe(`${theme} theme`, () => {
    test.beforeEach(({ page }) => useTheme(page, theme));

    for (const path of ['/', '/accounts', '/hot', '/calendar', '/consultancy', '/tasks', '/documents', '/reporting', '/reporting?tab=quarterly&section=joining', '/cases', '/problems', '/releases', '/data-quality', '/help']) {
      test(`${path} has no serious accessibility problems`, async ({ page, watch }) => {
        await page.goto(path);
        await expect(h1(page)).toBeVisible();
        await watch();
        await expectAccessible(page);
      });
    }

    for (const list of ['/accounts', '/cases']) {
      test(`a record from ${list} has no serious accessibility problems`, async ({ page, watch }) => {
        await page.goto(list);
        await page.locator(`table a[href^="${list}/"]`).first().click();
        await expect(page.locator('.record-command-bar')).toBeVisible();
        await watch();
        await expectAccessible(page);
      });
    }

    test('the search dialog has no serious accessibility problems', async ({ page, watch }) => {
      await page.goto('/accounts');
      await expect(h1(page)).toBeVisible();
      await watch();
      await page.keyboard.press('Control+k');
      const dialog = page.getByRole('dialog');
      await expect(dialog).toBeVisible();
      await expectAccessible(page, '.cmdk-modal');
      // Escape closes it and focus goes back to the page
      await page.keyboard.press('Escape');
      await expect(dialog).toHaveCount(0);
    });
  });
}

test('the page title follows the page', async ({ page, watch }) => {
  await page.goto('/accounts');
  await expect(h1(page)).toBeVisible();
  await expect(page).toHaveTitle(/^Customers/);
  await page.getByRole('link', { name: 'Cases', exact: true }).click();
  await expect(page).toHaveTitle(/^Cases/);
  await watch();
});

test('no page scrolls sideways on a narrow screen', async ({ page, watch }) => {
  await expectNoSidewaysScroll(page, ['/', '/accounts', '/calendar', '/consultancy', '/tasks', '/reporting', '/reporting?tab=quarterly&section=consultancy', '/cases', '/problems', '/estate-health']);
  await page.goto('/problems');
  await expectNoSidewaysScroll(page, [await page.locator('main a[href^="/problems/"]').first().getAttribute('href')]);
  await watch();
});

test('the Columns panel fits on a phone', async ({ page, watch }) => {
  await page.setViewportSize({ width: 375, height: 740 });
  await page.goto('/accounts');
  await page.getByRole('button', { name: 'Columns', exact: true }).click();
  const panel = page.getByRole('dialog', { name: 'Customize columns' });
  await expect.poll(async () => { const b = await panel.boundingBox(); return b.x >= 0 && b.x + b.width <= 375; }).toBe(true);
  await watch();
});
