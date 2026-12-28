import { expect, test } from './fixtures.js';

for (const [group, link, heading] of [
  ['Integrations', 'Connections', 'Connections'],
  ['Automation', 'Rules', /Automation/],
  ['Content & lists', 'Document Studio', 'Document Studio'],
  ['System', 'Settings', 'Settings'],
]) {
  test(`${heading} loads`, async ({ page, watch }) => {
    await page.goto('/');
    const menu = page.getByRole('navigation', { name: 'Admin navigation' });
    await menu.getByRole('button', { name: group }).click();
    await menu.getByRole('link', { name: link, exact: true }).click();
    await expect(page.getByRole('heading', { level: 1 })).toContainText(heading);
    await watch();
  });
}
