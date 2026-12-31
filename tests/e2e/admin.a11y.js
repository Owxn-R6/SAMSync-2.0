import { expect, test } from './fixtures.js';
import { expectAccessible, expectNoSidewaysScroll, themes, useTheme } from './a11y.js';

const h1 = (page) => page.getByRole('heading', { level: 1 });
// Overview links to the same pages, so the menu's own links are asked for
const menu = (page) => page.getByRole('navigation', { name: 'Admin navigation' });
const openGroups = (page) =>
  page.addInitScript(() => {
    // Not in the sandboxed preview frames, which have no storage
    if (window === window.top) localStorage.setItem('samsync_admin_nav', JSON.stringify({ open: ['people', 'integrations', 'automation', 'content', 'system'] }));
  });

for (const theme of themes) {
  test.describe(`${theme} theme`, () => {
    test.beforeEach(async ({ page }) => {
      await useTheme(page, theme);
      await openGroups(page);
    });

    for (const link of ['Overview', 'Users & Access', 'API Access', 'Rules', 'Scheduled jobs', 'Page Studio', 'Document Studio', 'Lists & templates', 'Connections', 'Import', 'Settings', 'Database', 'Audit Log', 'Documentation']) {
      test(`${link} has no serious accessibility problems`, async ({ page, watch }) => {
        await page.goto('/');
        await menu(page).getByRole('link', { name: link, exact: true }).click();
        // The title changes once the new page has rendered
        await expect(page).toHaveTitle(`${link} — Admin console`);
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
      await expect(dialog.locator(':focus')).toHaveCount(1);
      await expectAccessible(page, '.modal');
      await page.keyboard.press('Escape');
      await expect(dialog).toHaveCount(0);
      await expect(open).toBeFocused();
    });
  });
}

test('the skip link and page title work', async ({ page, watch }) => {
  await openGroups(page);
  await page.goto('/users');
  await expect(h1(page)).toBeVisible();
  await expect(page).toHaveTitle(/^Users & Access/);
  await page.keyboard.press('Tab');
  const skip = page.getByRole('link', { name: 'Skip to content' });
  await expect(skip).toBeFocused();
  await skip.press('Enter');
  await expect(page.locator('#main-content')).toBeFocused();
  await menu(page).getByRole('link', { name: 'Settings', exact: true }).click();
  await expect(page).toHaveTitle(/^Settings/);
  await watch();
});

test('no page scrolls sideways on a narrow screen', async ({ page, watch }) => {
  await expectNoSidewaysScroll(page, ['/', '/users', '/api-clients', '/connections', '/import', '/automation', '/document-studio', '/pages', '/lists', '/settings', '/audit', '/database']);
  await watch();
});
