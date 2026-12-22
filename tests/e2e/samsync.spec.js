import { expect, test } from './fixtures.js';

const h1 = (page) => page.getByRole('heading', { level: 1 });

for (const [path, heading] of [
  ['/', /Good (morning|afternoon|evening)/],
  ['/accounts', 'Accounts'],
  ['/cases', 'Support Cases'],
  ['/documents', 'All Documents'],
  ['/reporting', 'Reporting'],
  ['/calendar', /Calendar/],
]) {
  test(`${path} loads`, async ({ page, watch }) => {
    await page.goto(path);
    await expect(h1(page)).toContainText(heading);
    await watch();
  });
}

// Opens the first record in a list the way a person would
async function openFirst(page, list) {
  await page.goto(list);
  const link = page.locator(`table a[href^="${list}/"]`).first();
  await link.click();
  await expect(page).toHaveURL(new RegExp(`${list}/[^/?]+`));
  // The record's own bar: the list's heading is still there while the record page loads (and the document page has no h1)
  await expect(page.locator('.record-command-bar')).toBeVisible();
}

test('an account page loads and its tabs switch', async ({ page, watch }) => {
  await openFirst(page, '/accounts');
  await watch();
  const tabs = page.locator('.tabs button.tab-btn');
  expect(await tabs.count()).toBeGreaterThan(5);
  for (const tab of await tabs.all()) {
    await tab.click();
    await expect(tab).toHaveClass(/active/);
    await watch();
  }
});

test('a case page loads', async ({ page, watch }) => {
  await openFirst(page, '/cases');
  await watch();
});

test('a document page loads', async ({ page, watch }) => {
  await openFirst(page, '/documents');
  await watch();
});
