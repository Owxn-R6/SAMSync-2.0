import { expect, test } from './fixtures.js';

for (const [link, heading] of [
  ['Connections', 'Connections'],
  [/^Automation/, /Automation/],
  ['Document Studio', 'Document Studio'],
  ['Settings', 'Settings'],
]) {
  test(`${heading} loads`, async ({ page, watch }) => {
    await page.goto('/');
    await page.getByRole('link', { name: link, exact: true }).click();
    await expect(page.getByRole('heading', { level: 1 })).toContainText(heading);
    await watch();
  });
}
